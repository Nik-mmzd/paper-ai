using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Llm;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Core.Tests.Pipeline;

namespace PaperAi.Core.Tests.Llm;

public class CostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return respond(request, Bodies[^1]);
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string Completion(string usageExtra = "") =>
        """{"id":"x","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"{}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1000,"completion_tokens":500,"total_tokens":1500"""
        + usageExtra + "}}";

    [Fact]
    public void Openrouter_prices_are_per_token()
    {
        using var doc = JsonDocument.Parse("""{"data":[{"id":"a/b","pricing":{"prompt":"0.0000014","completion":"0.0000044"}},{"id":"free","pricing":{"prompt":"0","completion":"0"}},{"id":"none"}]}""");

        var models = LlmModelLister.ParseModels(doc.RootElement).ToDictionary(m => m.Id);

        Assert.Equal(1.4m, models["a/b"].Price!.PromptPerMillion);
        Assert.Equal(4.4m, models["a/b"].Price!.CompletionPerMillion);
        Assert.True(models["free"].Price!.IsFree);
        Assert.Null(models["none"].Price);
    }

    [Fact]
    public void Opencode_prices_are_per_million()
    {
        using var doc = JsonDocument.Parse("""{"data":[{"id":"glm","cost":{"text":{"input":{"price":0.56},"output":{"price":2.2}}}}]}""");

        var price = LlmModelLister.ParseModels(doc.RootElement).Single().Price!;

        Assert.Equal(0.56m, price.PromptPerMillion);
        Assert.Equal(2.2m, price.CompletionPerMillion);
        Assert.Equal(0.00056m + 0.0011m, price.Cost(1000, 500));
    }

    [Fact]
    public async Task Price_from_profile_wins_local_is_free_provider_is_looked_up_once()
    {
        var calls = 0;
        var handler = new Handler((_, _) =>
        {
            calls++;
            return Json("""{"data":[{"id":"paid/model","pricing":{"prompt":"0.000001","completion":"0.000002"}}]}""");
        });
        var pricing = new ModelPricing(new LlmModelLister(new HttpClient(handler)), TimeProvider.System, NullLogger<ModelPricing>.Instance);

        var manual = await pricing.ResolveAsync(new ModelProfile { BaseUrl = "https://x.example/v1", Model = "m", PromptPricePerMillion = 3 }, null, Ct);
        var local = await pricing.ResolveAsync(new ModelProfile { Provider = "custom", BaseUrl = "http://127.0.0.1:8080/v1", Model = "m" }, null, Ct);
        var remote = await pricing.ResolveAsync(new ModelProfile { BaseUrl = "https://p.example/v1", Model = "paid/model" }, "key", Ct);
        var again = await pricing.ResolveAsync(new ModelProfile { BaseUrl = "https://p.example/v1", Model = "paid/model" }, "key", Ct);

        Assert.Equal((3m, 0m, PriceSource.Profile), (manual!.PromptPerMillion, manual.CompletionPerMillion, manual.Source));
        Assert.Equal(PriceSource.Local, local!.Source);
        Assert.True(local.IsFree);
        Assert.Equal(1m, remote!.PromptPerMillion);
        Assert.Same(remote, again);
        Assert.Null(await pricing.ResolveAsync(new ModelProfile { BaseUrl = "https://p.example/v1", Model = "other" }, "key", Ct));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Openrouter_reports_the_exact_cost_and_is_asked_to()
    {
        var handler = new Handler((_, _) => Json(Completion(""","cost":0.0123""")));
        var client = new OpenAiCompatibleClient("https://openrouter.ai/api/v1", "k", "m", new AdaptiveLimiter(1), new FakeTimeProvider(),
            NullLogger.Instance, transport: new HttpClient(handler), price: new ModelPrice(1, 1, PriceSource.Provider));

        var response = await client.CompleteAsync(new LlmRequest("s", "u", "n", """{"type":"object"}"""), Ct);

        Assert.Equal(0.0123m, response.Cost);
        Assert.Contains("\"usage\":{\"include\":true}", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cost_is_computed_from_the_price_when_not_reported()
    {
        var handler = new Handler((_, _) => Json(Completion()));
        var client = new OpenAiCompatibleClient("https://api.example/v1", "k", "m", new AdaptiveLimiter(1), new FakeTimeProvider(),
            NullLogger.Instance, transport: new HttpClient(handler), price: new ModelPrice(2, 10, PriceSource.Profile));

        var response = await client.CompleteAsync(new LlmRequest("s", "u", "n", """{"type":"object"}"""), Ct);

        Assert.Equal(0.002m + 0.005m, response.Cost);
        Assert.DoesNotContain("\"usage\"", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_price_leaves_the_cost_unknown()
    {
        var handler = new Handler((_, _) => Json(Completion()));
        var client = new OpenAiCompatibleClient("https://api.example/v1", "k", "m", new AdaptiveLimiter(1), new FakeTimeProvider(),
            NullLogger.Instance, transport: new HttpClient(handler));

        var response = await client.CompleteAsync(new LlmRequest("s", "u", "n", """{"type":"object"}"""), Ct);
        var meter = new UsageMeter();
        meter.Add(response);

        Assert.Null(response.Cost);
        Assert.False(meter.CostComplete);
    }

    [Fact]
    public async Task Per_run_limit_stops_the_model_and_keeps_posts_queued()
    {
        using var h = new PipelineHarness();
        h.Llm.Price = new ModelPrice(1, 1, PriceSource.Provider);
        h.Llm.CostPerAnswer = 0.01m;
        await SetLimitsAsync(h, perRun: 0.025m, perMonth: null);
        await h.AddSourceAsync("https://a.example/rss", "A",
            Enumerable.Range(1, 6).Select(i => Make.News($"n{i}", Make.Now.AddMinutes(-i), $"Новость {i}", title: $"Новость {i}")).ToArray());

        var outcome = await h.RunAsync(new RunOptions(RunTrigger.Cli) { MaxParallelRequests = 1 });

        Assert.True(outcome.StoppedByBudget);
        Assert.Equal(RunStatus.Failed, outcome.Status);
        Assert.Equal(3, h.Llm.AnalysisCalls);
        Assert.Equal(0.03m, outcome.Usage.CostUsd);
        Assert.Null(outcome.IssueId);
    }

    [Fact]
    public async Task Thirty_day_limit_counts_earlier_runs()
    {
        using var h = new PipelineHarness();
        h.Llm.Price = new ModelPrice(1, 1, PriceSource.Provider);
        h.Llm.CostPerAnswer = 0.01m;
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Make.Now.AddHours(-1), "Новость", title: "Новость"));
        var first = await h.RunAsync();
        Assert.Equal(RunStatus.Succeeded, first.Status);
        Assert.Equal(0.02m, first.Usage.CostUsd);

        await SetLimitsAsync(h, perRun: null, perMonth: 0.02m);
        h.Plugin.Items["https://a.example/rss"].Add(Make.News("a2", Make.Now.AddMinutes(30), "Ещё", title: "Ещё"));
        h.Time.Advance(TimeSpan.FromHours(1));
        var second = await h.RunAsync();

        Assert.True(second.StoppedByBudget);
        Assert.Equal(0m, second.Usage.CostUsd);
        var month = await h.Runs.GetUsageSinceAsync(Make.Now.AddDays(-30), Ct);
        Assert.Equal(0.02m, month.CostUsd);
        Assert.True(month.CostComplete);
    }

    [Fact]
    public async Task Free_models_are_never_limited()
    {
        using var h = new PipelineHarness();
        h.Llm.Price = new ModelPrice(0, 0, PriceSource.Local);
        await SetLimitsAsync(h, perRun: 0.000001m, perMonth: 0.000001m);
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Make.Now.AddHours(-1), "Новость", title: "Новость"));

        var outcome = await h.RunAsync();

        Assert.Equal(RunStatus.Succeeded, outcome.Status);
        Assert.False(outcome.StoppedByBudget);
        Assert.Equal(0m, outcome.Issue!.Stats.CostUsd);
    }

    [Fact]
    public async Task Issue_list_shows_what_the_run_spent()
    {
        using var h = new PipelineHarness();
        h.Llm.CostPerAnswer = 0.005m;
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Make.Now.AddHours(-1), "Новость", title: "Новость"));
        var outcome = await h.RunAsync();

        var summary = (await h.Issues.ListAsync(null, 10, Ct)).Single();

        Assert.Equal(outcome.IssueId, summary.Id);
        Assert.Equal(0.01m, summary.Usage!.CostUsd);
        Assert.Equal(240, summary.Usage.Tokens);
    }

    private static async Task SetLimitsAsync(PipelineHarness h, decimal? perRun, decimal? perMonth)
    {
        var s = h.Settings.Get();
        s.Model.MaxCostPerRunUsd = perRun;
        s.Model.MaxCostPer30DaysUsd = perMonth;
        await h.Settings.SaveAsync(s, Ct);
    }
}
