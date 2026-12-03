using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.CompilerServices;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests.Pipeline;

public class FullTextFetcherTests
{
    private static readonly string Paragraph =
        "Разработчики выпустили новую версию программы с поддержкой нового протокола и множеством исправлений. " +
        "Изменения затрагивают сетевой стек, работу с файлами и интерфейс настройки, а также документацию. ";

    private static readonly string Article = $"""
        <html><head><title>Новость</title></head><body>
        <div id="content"><h1>Выпуск 2.0</h1>
        <p>{Paragraph}{Paragraph}</p><p>{Paragraph}</p><p>{Paragraph}{Paragraph}</p>
        <a name="comments"></a>
        <table class="cblk"><tr><td class="ctxt"><p>Гераньки роятся, агрегаты новостей имеются. {Paragraph}</p></td></tr></table>
        </div></body></html>
        """;

    private const string ServicePipePage = """
        <!DOCTYPE html><html><head><meta http-equiv="Content-Type" content="text/html; charset=UTF-8"></head>
        <script src="https://servicepipe.tech/loaders/x.js" async></script>
        <body><div id="id_spinner" class="spinner-container"><js-challenge-loader class="spinner-loader"></js-challenge-loader></div>
        <script>function get_cookie_spsn() { return "spsn=1_"; }</script></body></html>
        """;

    private static FullTextFetcher Fetcher(string html, HttpStatusCode status = HttpStatusCode.OK, params IArticlePlugin[] plugins) =>
        new(new HttpClient(new PageHandler(html, status)), NullLogger<FullTextFetcher>.Instance, new FakeCatalog(plugins));

    [Fact]
    public async Task A_page_the_core_cannot_read_is_asked_from_article_plugins()
    {
        var broken = new FakeArticlePlugin("broken", _ => throw new InvalidOperationException("browser crashed"));
        var other = new FakeArticlePlugin("other", _ => null);
        var browser = new FakeArticlePlugin("browser", r => new ArticlePage(Article, r.Url));

        var result = await Fetcher(ServicePipePage, HttpStatusCode.OK, broken, other, browser)
            .FetchAsync("https://tass.example/1", ["//table[@class='cblk']"], TestContext.Current.CancellationToken);

        Assert.Equal(FullTextOutcome.Ok, result.Outcome);
        Assert.Equal("browser", result.PluginId);
        Assert.Contains("сетевой стек", result.Text);
        Assert.DoesNotContain("Гераньки", result.Text);
        Assert.Equal([ArticleProblem.Blocked], browser.Requests.Select(r => r.Problem));
        Assert.Single(other.Requests);
    }

    [Fact]
    public async Task Article_plugins_are_not_asked_when_the_core_reads_the_page_itself()
    {
        var browser = new FakeArticlePlugin("browser", r => new ArticlePage(Article, r.Url));

        var result = await Fetcher(Article, HttpStatusCode.OK, browser).FetchAsync("https://news.example/1", [], TestContext.Current.CancellationToken);

        Assert.Null(result.PluginId);
        Assert.Empty(browser.Requests);
    }

    [Fact]
    public async Task A_refusal_goes_to_plugins_and_without_their_help_stays_a_network_error()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = new FakeArticlePlugin("browser", r => new ArticlePage(Article, r.Url));

        var viaPlugin = await Fetcher("Forbidden", HttpStatusCode.Forbidden, browser).FetchAsync("https://news.example/1", [], ct);
        Assert.Equal(FullTextOutcome.Ok, viaPlugin.Outcome);
        Assert.Equal(ArticleProblem.Refused, Assert.Single(browser.Requests).Problem);

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetcher("Forbidden", HttpStatusCode.Forbidden).FetchAsync("https://news.example/1", [], ct));
        var challenge = await Fetcher(ServicePipePage, HttpStatusCode.Forbidden).FetchAsync("https://tass.example/1", [], ct);
        Assert.Equal(FullTextOutcome.Blocked, challenge.Outcome);
    }

    [Fact]
    public async Task A_plugin_page_that_is_still_a_check_does_not_count()
    {
        var stuck = new FakeArticlePlugin("stuck", r => new ArticlePage(ServicePipePage, r.Url));

        var result = await Fetcher(ServicePipePage, HttpStatusCode.OK, stuck).FetchAsync("https://tass.example/1", [], TestContext.Current.CancellationToken);

        Assert.Equal(FullTextOutcome.Blocked, result.Outcome);
    }

    [Fact]
    public async Task Parts_matching_the_XPath_expressions_are_dropped_before_extraction()
    {
        var ct = TestContext.Current.CancellationToken;

        var plain = await Fetcher(Article).FetchAsync("https://news.example/1", [], ct);
        var cleaned = await Fetcher(Article).FetchAsync("https://news.example/1", ["//a[@name='comments']/following::*"], ct);

        Assert.Equal(FullTextOutcome.Ok, plain.Outcome);
        Assert.Contains("Гераньки", plain.Text);
        Assert.Equal(FullTextOutcome.Ok, cleaned.Outcome);
        Assert.DoesNotContain("Гераньки", cleaned.Text);
        Assert.Contains("сетевой стек", cleaned.Text);
    }

    [Fact]
    public async Task A_broken_expression_is_skipped()
    {
        var result = await Fetcher(Article).FetchAsync("https://news.example/1", ["//a[", "//table[@class='cblk']"],
            TestContext.Current.CancellationToken);

        Assert.Equal(FullTextOutcome.Ok, result.Outcome);
        Assert.DoesNotContain("Гераньки", result.Text);
    }

    [Fact]
    public async Task An_anti_bot_stand_in_page_is_reported_as_blocked()
    {
        var result = await Fetcher(ServicePipePage).FetchAsync("https://tass.example/1", [], TestContext.Current.CancellationToken);

        Assert.Equal(FullTextOutcome.Blocked, result.Outcome);
        Assert.Null(result.Text);
    }

    [Fact]
    public async Task An_Anubis_proof_of_work_page_is_reported_as_blocked()
    {
        const string anubis = """
            <!doctype html><html><head><title>Making sure you're not a bot!</title>
            <script id="anubis_version" type="application/json">"v1.21.0"</script>
            <script id="anubis_challenge" type="application/json">{"challenge":"abc","rules":{"difficulty":4}}</script>
            <script async type="module" src="/.within.website/x/cmd/anubis/static/js/main.mjs"></script></head>
            <body><main><h1 id="title">Making sure you're not a bot!</h1></main></body></html>
            """;

        var result = await Fetcher(anubis).FetchAsync("https://git.example/1", [], TestContext.Current.CancellationToken);

        Assert.Equal(FullTextOutcome.Blocked, result.Outcome);
    }

    [Fact]
    public async Task The_User_Agent_from_the_settings_is_used_unless_a_request_sets_its_own()
    {
        var current = "";
        var seen = new List<string>();
        var client = new HttpClient(new Sources.HttpClientFactory.UserAgentHandler(() => current) { InnerHandler = new CaptureHandler(seen) });
        var ct = TestContext.Current.CancellationToken;

        await client.GetAsync("https://a.example/", ct);
        current = "MyReader/2.0";
        await client.GetAsync("https://a.example/", ct);
        using var own = new HttpRequestMessage(HttpMethod.Get, "https://a.example/");
        own.Headers.UserAgent.ParseAdd("Plugin/1.0");
        await client.SendAsync(own, ct);

        Assert.Equal([Sources.HttpClientFactory.UserAgent, "MyReader/2.0", "Plugin/1.0"], seen);
    }

    [Theory]
    [InlineData("//div[@id='comments']", true)]
    [InlineData("//a[@name='comments']/following::*", true)]
    [InlineData("//a[", false)]
    [InlineData("div[[", false)]
    public void Expressions_are_checked_before_saving(string expression, bool valid) =>
        Assert.Equal(valid, FullTextFetcher.CheckExpression(expression) is null);

    [Fact]
    public void The_setting_holds_one_expression_per_line() =>
        Assert.Equal(["//a", "//b"], FullTextFetcher.ParseExpressions(" //a \r\n\n//b\n"));

    [Fact]
    public async Task Blocked_articles_are_remembered_and_counted_per_source()
    {
        using var h = new PipelineHarness();
        h.FullText.Blocked.Add("https://tass.example/1");
        var sourceId = await h.AddSourceAsync("https://tass.example/rss", "TASS",
            Make.News("t1", Make.Now.AddHours(-1), "Коротко [rubric=Политика]", title: "Коротко", url: "https://tass.example/1", needsFullText: true));

        var outcome = await h.RunAsync();

        Assert.Equal(1, outcome.Counters.FullTextBlocked);
        var stats = await h.Items.GetFullTextStatsAsync(Make.Now.AddDays(-1), CancellationToken.None);
        Assert.Equal(new FullTextStats(0, 0, 1), stats[sourceId]);
    }

    private sealed class CaptureHandler(List<string> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            seen.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class FakeArticlePlugin(string id, Func<ArticleRequest, ArticlePage?> answer) : IArticlePlugin
    {
        public List<ArticleRequest> Requests { get; } = [];
        public PluginInfo Info { get; } = new(id, id, "1.0");
        public SettingsSchema PluginSettings => SettingsSchema.Empty;
        public Task InitializeAsync(IPluginHost host, CancellationToken ct) => Task.CompletedTask;

        public Task<ArticlePage?> GetPageAsync(ArticleRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class FakeCatalog(IReadOnlyList<IArticlePlugin> articles) : ISourceCatalog
    {
        public IReadOnlyList<ISourcePlugin> Plugins => [];
        public IReadOnlyList<IArticlePlugin> ArticlePlugins => articles;
        public IReadOnlyList<IPresentationPlugin> PresentationPlugins => [];
        public IReadOnlyList<PluginEntry> Entries => articles.Select(a => new PluginEntry(a, PluginOrigin.User, null)).ToList();
        public IReadOnlyList<PluginProblem> Problems => [];
        public ISourcePlugin? Find(string pluginId) => null;
        public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class PageHandler(string html, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
                RequestMessage = request,
            });
    }
}
