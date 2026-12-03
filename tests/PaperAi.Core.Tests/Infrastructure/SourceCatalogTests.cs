using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Paths;
using PaperAi.Core.Secrets;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests.Infrastructure;

public class SourceCatalogTests
{
    [Fact]
    public async Task Source_and_article_plugins_are_told_apart()
    {
        using var temp = new TempDirectory();
        var paths = new PortableAppPaths(temp.Path, temp.Combine("data"), temp.Combine("out"));
        paths.EnsureCreated();
        var settings = new JsonSettingsStore(paths.SettingsFile, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("en-US"));
        var source = new FakeSourcePlugin();
        var article = new BrowserPlugin();
        var catalog = new SourceCatalog([source, article], paths, new MemorySecretStore(), settings, new HttpClient(),
            new FakeTimeProvider(), NullLoggerFactory.Instance);

        await catalog.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal([source], catalog.Plugins);
        Assert.Equal([article], catalog.ArticlePlugins);
        Assert.Equal(["fake", "browser"], catalog.Entries.Select(e => e.Plugin.Info.Id));
        Assert.Null(catalog.Find("browser"));
        Assert.True(article.Initialized);
        // Sign-in is optional for plugins: the defaults say none is needed.
        Assert.Equal(AuthStatus.NotRequired, (await ((IPlugin)article).GetAuthStateAsync(TestContext.Current.CancellationToken)).Status);
    }

    private sealed class BrowserPlugin : IArticlePlugin
    {
        public bool Initialized { get; private set; }
        public PluginInfo Info { get; } = new("browser", "Browser", "1.0");
        public SettingsSchema PluginSettings => SettingsSchema.Empty;

        public Task InitializeAsync(IPluginHost host, CancellationToken ct)
        {
            Initialized = true;
            return Task.CompletedTask;
        }

        public Task<ArticlePage?> GetPageAsync(ArticleRequest request, CancellationToken ct) => Task.FromResult<ArticlePage?>(null);
    }
}
