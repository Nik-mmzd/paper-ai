using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Paths;
using PaperAi.Core.Secrets;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;
using PaperAi.Core.Updates;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests.Updates;

public class UpdateCheckerTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3.0")]
    [InlineData("1.2", "1.2.0.0")]
    [InlineData("V0.10.0", "0.10.0.0")]
    [InlineData("1.2.3+abc", "1.2.3.0")]
    [InlineData("1.2.0-beta", null)]
    [InlineData("release-7", null)]
    [InlineData("1.2.3.4.5", null)]
    public void Reads_release_tags(string tag, string? expected)
    {
        Assert.Equal(expected is not null, VersionText.TryParse(tag, out var version));
        if (expected is not null)
            Assert.Equal(Version.Parse(expected), version);
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("0.1.0", "0.1", false)]
    [InlineData("0.1.1", "0.1", true)]
    [InlineData("1.0.0-rc1", "0.9.0", false)]
    [InlineData("0.9.0", "1.0", false)]
    [InlineData("2.0", "free-form", false)]
    public void Only_a_stable_greater_version_is_newer(string latest, string current, bool newer) =>
        Assert.Equal(newer, VersionText.IsNewer(latest, current));

    [Fact]
    public async Task GitHub_answer_is_read_and_a_missing_release_is_no_release()
    {
        var handler = new Handler(r => r.RequestUri!.AbsolutePath switch
        {
            "/repos/owner/app/releases/latest" => Json(HttpStatusCode.OK,
                """{"tag_name":"v0.2.0","html_url":"https://github.com/owner/app/releases/tag/v0.2.0","draft":false,"prerelease":false}"""),
            _ => Json(HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
        });
        var source = new GitHubReleaseSource(new HttpClient(handler));
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(new ReleaseInfo("0.2.0", "https://github.com/owner/app/releases/tag/v0.2.0"), await source.GetLatestAsync("owner/app", ct));
        Assert.Null(await source.GetLatestAsync("owner/none", ct));
        Assert.Contains("application/vnd.github+json", handler.Accept);
        await Assert.ThrowsAsync<ArgumentException>(() => source.GetLatestAsync("../etc", ct));
    }

    [Fact]
    public async Task Finds_newer_versions_of_the_application_and_of_plugins_that_name_a_repository()
    {
        using var temp = new TempDirectory();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        var (checker, state, settings, catalog) = await CreateAsync(temp, time, new Dictionary<string, ReleaseInfo?>
        {
            [ProjectLinks.Repository] = new("99.0.0", "https://example.com/app"),
            ["someone/plugin"] = new("1.1.0", "https://example.com/plugin"),
            ["someone/current"] = new("2.0.0", "https://example.com/current"),
        },
        new TestPlugin("newer", "1.0.0", "someone/plugin"),
        new TestPlugin("same", "2.0.0", "someone/current"),
        new TestPlugin("bundled", "0.1.0", null));
        var ct = TestContext.Current.CancellationToken;

        var result = await checker.CheckNowAsync(ct);

        Assert.False(result.Failed);
        Assert.Equal(new AvailableUpdate(null, VersionText.Application, "99.0.0", "https://example.com/app"), result.Application);
        Assert.Equal("1.1.0", result.ForPlugin("newer")?.LatestVersion);
        Assert.Null(result.ForPlugin("same"));
        Assert.Null(result.ForPlugin("bundled"));

        // The next start remembers the answer and waits a day before asking again.
        var reloaded = new UpdateChecker(new FakeReleases([]), catalog, state, settings, time, NullLogger<UpdateChecker>.Instance);
        await reloaded.LoadAsync(ct);
        Assert.Equal(2, reloaded.Last!.Updates.Count);
        Assert.False(reloaded.IsDue());
        time.Advance(UpdateChecker.Interval);
        Assert.True(reloaded.IsDue());

        var s = settings.Get();
        s.General.CheckForUpdates = false;
        await settings.SaveAsync(s, ct);
        Assert.False(reloaded.IsDue());
    }

    [Fact]
    public async Task A_failed_request_is_retried_sooner_and_does_not_hide_other_answers()
    {
        using var temp = new TempDirectory();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        var (checker, _, _, _) = await CreateAsync(temp, time, new Dictionary<string, ReleaseInfo?>
        {
            [ProjectLinks.Repository] = new("99.0.0", "https://example.com/app"),
        },
        new TestPlugin("broken", "1.0.0", "someone/broken"));

        var result = await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Failed);
        Assert.NotNull(result.Application);
        time.Advance(TimeSpan.FromHours(1));
        Assert.True(checker.IsDue());
    }

    private static async Task<(UpdateChecker Checker, AppStateRepository State, JsonSettingsStore Settings, ISourceCatalog Catalog)> CreateAsync(
        TempDirectory temp, TimeProvider time, Dictionary<string, ReleaseInfo?> releases, params ISourcePlugin[] plugins)
    {
        var paths = new PortableAppPaths(temp.Path, temp.Combine("data"), temp.Combine("out"));
        paths.EnsureCreated();
        var settings = new JsonSettingsStore(paths.SettingsFile, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("en-US"));
        var db = new Database(paths.DatabaseFile, NullLogger<Database>.Instance);
        await db.MigrateAsync(TestContext.Current.CancellationToken);
        var state = new AppStateRepository(db);
        var catalog = new SourceCatalog(plugins, paths, new MemorySecretStore(), settings, new HttpClient(), time, NullLoggerFactory.Instance);
        var checker = new UpdateChecker(new FakeReleases(releases), catalog, state, settings, time, NullLogger<UpdateChecker>.Instance);
        return (checker, state, settings, catalog);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string Accept { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Accept = request.Headers.Accept.ToString();
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeReleases(Dictionary<string, ReleaseInfo?> releases) : IReleaseSource
    {
        public Task<ReleaseInfo?> GetLatestAsync(string repository, CancellationToken ct) =>
            releases.TryGetValue(repository, out var release)
                ? Task.FromResult(release)
                : Task.FromException<ReleaseInfo?>(new HttpRequestException("503"));
    }

    private sealed class TestPlugin(string id, string version, string? repository) : ISourcePlugin
    {
        public PluginInfo Info { get; } = new(id, id, version) { UpdateRepository = repository };
        public SettingsSchema PluginSettings => SettingsSchema.Empty;
        public SettingsSchema SourceSettings => SettingsSchema.Empty;
        public Task InitializeAsync(IPluginHost host, CancellationToken ct) => Task.CompletedTask;
        public Task<AuthState> GetAuthStateAsync(CancellationToken ct) => Task.FromResult(AuthState.NotRequired);
        public Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct) => Task.FromResult(AuthStep.Done());

        public async IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct) =>
            Task.FromResult(new FetchResult([], null));
    }
}
