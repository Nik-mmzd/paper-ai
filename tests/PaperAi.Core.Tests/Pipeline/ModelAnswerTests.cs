using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Llm;
using PaperAi.Core.Pipeline;

namespace PaperAi.Core.Tests.Pipeline;

public class ModelAnswerTests
{
    private static readonly string[] Rubrics = ["Политика", "Технологии", "Разное"];

    private static StoryAnalyzer Analyzer(FakeLlmClient? client = null) =>
        new(client ?? new FakeLlmClient(_ => "{}"), "", "ru", Rubrics, 6000, new UsageMeter(), NullLogger.Instance);

    private static Story OneStory(string text = "текст", string? title = "Заголовок") =>
        ThreadAssembler.Build([Make.Item(1, text, title: title)], [], 0)[0];

    [Theory]
    [InlineData("""{"verdict":"keep","rubric":"Технологии","title":"T","summary":"S","importance":4}""")]
    [InlineData("```json\n{\"verdict\": \"keep\", \"rubric\": \"Технологии\", \"title\": \"T\", \"summary\": \"S\", \"importance\": 4}\n```")]
    [InlineData("""Вот ответ: {"verdict":"keep","rubric":"Технологии","title":"T","summary":"S","importance":"4"} — готово.""")]
    [InlineData("""<think>Let me think about {braces} here.</think>{"verdict":"keep","rubric":"технологии","title":"T","summary":"S","importance":4,}""")]
    public void Tolerant_parsing(string answer)
    {
        var a = Analyzer().Parse(answer, OneStory());

        Assert.NotNull(a);
        Assert.Equal(Verdicts.Keep, a.Verdict);
        Assert.Equal("Технологии", a.Rubric);
        Assert.Equal(4, a.Importance);
    }

    [Fact]
    public void Braces_inside_strings_do_not_confuse_the_parser()
    {
        var obj = JsonAnswer.TryParseObject("""noise {"title":"a } b { c","n":1} tail""");

        Assert.Equal("a } b { c", JsonAnswer.GetString(obj!, "title"));
    }

    [Theory]
    [InlineData("advertising", Verdicts.Ad)]
    [InlineData("Skip", Verdicts.Skip)]
    [InlineData("include", Verdicts.Keep)]
    [InlineData("maybe", null)]
    public void Verdict_synonyms(string value, string? expected) =>
        Assert.Equal(expected, StoryAnalyzer.NormalizeVerdict(value));

    [Theory]
    [InlineData("Технологии", "Технологии")]
    [InlineData("технологии ", "Технологии")]
    [InlineData("Технологии и наука", "Технологии")]
    [InlineData("Спорт", "Разное")]
    [InlineData(null, "Разное")]
    public void Rubric_is_mapped_to_the_list(string? value, string expected) =>
        Assert.Equal(expected, StoryAnalyzer.MatchRubric(value, Rubrics));

    [Fact]
    public void Importance_is_clamped_and_defaults_to_three()
    {
        var high = Analyzer().Parse("""{"verdict":"keep","rubric":"x","title":"T","summary":"S","importance":9}""", OneStory());
        var missing = Analyzer().Parse("""{"verdict":"keep","rubric":"x","title":"T","summary":"S"}""", OneStory());

        Assert.Equal(5, high!.Importance);
        Assert.Equal(3, missing!.Importance);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"verdict":"keep","rubric":"x","title":"T"}""")]
    [InlineData("""{"verdict":"perhaps","summary":"S"}""")]
    public void Unusable_answers_are_rejected(string answer) =>
        Assert.Null(Analyzer().Parse(answer, OneStory()));

    [Fact]
    public void Ad_verdict_needs_no_summary()
    {
        var a = Analyzer().Parse("""{"verdict":"ad"}""", OneStory());

        Assert.Equal(Verdicts.Ad, a!.Verdict);
    }

    [Fact]
    public async Task Retries_once_then_gives_up()
    {
        var client = new FakeLlmClient(_ => "sorry, I cannot");
        var outcome = await Analyzer(client).AnalyzeAsync(OneStory(), "src", null, TestContext.Current.CancellationToken);

        Assert.Null(outcome.Analysis);
        Assert.Equal(2, client.AnalysisCalls);
    }

    [Fact]
    public async Task Second_attempt_can_succeed()
    {
        var calls = 0;
        var client = new FakeLlmClient(_ => ++calls == 1
            ? "garbage"
            : """{"verdict":"skip","rubric":"Разное","title":"T","summary":"S","importance":1}""");

        var outcome = await Analyzer(client).AnalyzeAsync(OneStory(), "src", null, TestContext.Current.CancellationToken);

        Assert.Equal(Verdicts.Skip, outcome.Analysis!.Verdict);
    }

    [Fact]
    public async Task Cached_result_is_reused_when_the_hash_matches()
    {
        var analyzer = Analyzer(new FakeLlmClient(_ => throw new InvalidOperationException("must not be called")));
        var story = OneStory();
        var hash = analyzer.ComputeHash(analyzer.BuildUserMessage(story, "src"));
        var cache = new PaperAi.Core.Storage.AnalysisCache();
        cache.Add(story.Anchor.Id, "main", "another hash", new Analysis(Verdicts.Skip, "Разное", "Old", "S", 1).ToJson());
        cache.Add(story.Anchor.Id, "other", hash, new Analysis(Verdicts.Keep, "Технологии", "T", "S", 3).ToJson());

        var outcome = await analyzer.AnalyzeAsync(story, "src", cache, TestContext.Current.CancellationToken);

        Assert.True(outcome.FromCache);
        Assert.Equal("T", outcome.Analysis!.Title);
    }

    [Fact]
    public void Another_model_does_not_reuse_the_cached_analysis()
    {
        var story = OneStory();
        string Hash(string model)
        {
            var analyzer = Analyzer(new FakeLlmClient(_ => "{}") { Model = model });
            return analyzer.ComputeHash(analyzer.BuildUserMessage(story, "src"));
        }

        Assert.Equal(Hash("qwen3.5:4b"), Hash("qwen3.5:4b"));
        Assert.NotEqual(Hash("qwen3.5:4b"), Hash("claude-haiku-5-5"));
    }

    [Fact]
    public void Long_text_is_cut_to_the_limit()
    {
        var analyzer = new StoryAnalyzer(new FakeLlmClient(_ => "{}"), "", "ru", Rubrics, 500, new UsageMeter(), NullLogger.Instance);
        var story = OneStory(string.Join(' ', Enumerable.Repeat("слово", 1000)));

        var message = analyzer.BuildUserMessage(story, "src");

        Assert.InRange(message.Length, 500, 800);
        Assert.Contains("…", message);
    }
}
