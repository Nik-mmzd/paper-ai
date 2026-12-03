using PaperAi.Core.Issues;
using PaperAi.Core.Text;

namespace PaperAi.Core.Tests.Issues;

public class SoftHyphenatorTests
{
    private static string Show(string s) => s.Replace(SoftHyphenator.SoftHyphen, '-');

    [Theory]
    [InlineData("переносы", "пе-ре-но-сы")]
    [InlineData("сегодня", "се-год-ня")]
    [InlineData("подъезд", "подъ-езд")]
    [InlineData("карта", "кар-та")]
    [InlineData("программирование", "прог-рам-ми-ро-ва-ние")]
    public void Russian_words(string word, string expected) =>
        Assert.Equal(expected, Show(SoftHyphenator.HyphenateRussianWord(word)));

    [Theory]
    [InlineData("окно")]
    [InlineData("МВД")]
    [InlineData("РОСКОСМОС")]
    public void Short_words_and_abbreviations_stay_whole(string word) =>
        Assert.Equal(word, SoftHyphenator.HyphenateRussianWord(word));

    [Theory]
    [InlineData("обороноспособность")]
    [InlineData("Достопримечательность")]
    [InlineData("электрификация")]
    [InlineData("аэропорт")]
    public void Never_leaves_a_single_letter_on_a_line(string word)
    {
        var parts = SoftHyphenator.HyphenateRussianWord(word).Split(SoftHyphenator.SoftHyphen);

        Assert.True(parts.Length > 1);
        Assert.All(parts.Skip(1).SkipLast(1).Prepend(parts[0]).Append(parts[^1]), p => Assert.True(p.Length >= 2, p));
        Assert.Equal(word, string.Concat(parts));
    }

    [Fact]
    public void Keeps_case_punctuation_and_latin_words()
    {
        var text = "Обновление Linux-ядра: «Производительность» выросла, see https://example.com/переносы.";

        var result = SoftHyphenator.Hyphenate(text, "ru");

        Assert.Equal(text, result.Replace(SoftHyphenator.SoftHyphen.ToString(), ""));
        Assert.Contains("Об-нов-ле-ние", Show(result));
        Assert.Contains("Linux", result);
    }

    [Fact]
    public void Other_languages_are_left_to_css() =>
        Assert.Equal("hyphenation", SoftHyphenator.Hyphenate("hyphenation", "en"));
}

public class IssueImprintAndHyphenationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Html_gets_soft_hyphens_markdown_does_not()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var html = await renderer.RenderTextAsync(issue, 1, "newspaper", IssueTestKit.Layout(), Ct);
        var md = await renderer.RenderTextAsync(issue, 1, "markdown", IssueTestKit.Layout(), Ct);

        Assert.Contains(SoftHyphenator.SoftHyphen.ToString(), html, StringComparison.Ordinal);
        Assert.DoesNotContain(SoftHyphenator.SoftHyphen.ToString(), md, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("newspaper")]
    [InlineData("digest")]
    [InlineData("markdown")]
    public async Task Imprint_credits_the_models(string template)
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru") with { EditorModel = "qwen3.5:4b", TriageModel = "tiny:1b" };

        var text = await renderer.RenderTextAsync(issue, 1, template, IssueTestKit.Layout(), Ct);

        Assert.Contains("Главный редактор — qwen3.5:4b. Отбор новостей — tiny:1b. Подготовлено в Paper AI", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Imprint_without_models_is_unchanged()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));

        var html = await renderer.RenderTextAsync(IssueTestKit.LoadSample("en"), 1, "newspaper", IssueTestKit.Layout(), Ct);

        Assert.Contains("<p class=\"imprint\">Made with Paper AI</p>", html, StringComparison.Ordinal);
    }
}
