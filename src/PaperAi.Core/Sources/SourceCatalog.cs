using System.Net;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Plugins;

namespace PaperAi.Core.Sources;

/// <summary>Loaded source plugins.</summary>
public interface ISourceCatalog
{
    /// <summary>All initialized source plugins.</summary>
    IReadOnlyList<ISourcePlugin> Plugins { get; }

    /// <summary>All initialized article plugins, in the order the core asks them.</summary>
    IReadOnlyList<IArticlePlugin> ArticlePlugins { get; }

    /// <summary>All initialized presentation plugins.</summary>
    IReadOnlyList<IPresentationPlugin> PresentationPlugins { get; }

    /// <summary>Initialized plugins with their origin, built-in first.</summary>
    IReadOnlyList<PluginEntry> Entries { get; }

    /// <summary>Plugin folders that could not be loaded or initialized.</summary>
    IReadOnlyList<PluginProblem> Problems { get; }

    /// <summary>Returns the source plugin with the id, or <c>null</c>.</summary>
    ISourcePlugin? Find(string pluginId);

    /// <summary>Initializes the plugins once; later calls return immediately.</summary>
    Task InitializeAsync(CancellationToken ct);
}

/// <summary>
/// Catalog of source plugins: the ones compiled into the application, then the folders in <c>plugins\</c> next to the
/// program (bundled) and in the data folder (added by the user). A plugin whose id is already taken, or which fails to
/// load or initialize, is left out and reported in <see cref="Problems"/>.
/// </summary>
public sealed class SourceCatalog(
    IEnumerable<IPlugin> plugins,
    IAppPaths paths,
    ISecretStore secrets,
    ISettingsStore settings,
    HttpClient httpClient,
    TimeProvider time,
    ILoggerFactory loggerFactory) : ISourceCatalog
{
    private readonly List<PluginEntry> _entries = plugins.Select(p => new PluginEntry(p, PluginOrigin.BuiltIn, null)).ToList();
    private readonly List<PluginProblem> _problems = [];
    private IReadOnlyList<ISourcePlugin> _plugins = plugins.OfType<ISourcePlugin>().ToList();
    private IReadOnlyList<IArticlePlugin> _articlePlugins = plugins.OfType<IArticlePlugin>().ToList();
    private IReadOnlyList<IPresentationPlugin> _presentationPlugins = plugins.OfType<IPresentationPlugin>().ToList();
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    /// <inheritdoc />
    public IReadOnlyList<ISourcePlugin> Plugins => _plugins;

    /// <inheritdoc />
    public IReadOnlyList<IArticlePlugin> ArticlePlugins => _articlePlugins;

    /// <inheritdoc />
    public IReadOnlyList<IPresentationPlugin> PresentationPlugins => _presentationPlugins;

    /// <inheritdoc />
    public IReadOnlyList<PluginEntry> Entries => _entries;

    /// <inheritdoc />
    public IReadOnlyList<PluginProblem> Problems => _problems;

    /// <inheritdoc />
    public ISourcePlugin? Find(string pluginId) =>
        _plugins.FirstOrDefault(p => string.Equals(p.Info.Id, pluginId, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken ct)
    {
        if (_initialized)
            return;
        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized)
                return;
            var logger = loggerFactory.CreateLogger<SourceCatalog>();
            var (loaded, problems) = await Task.Run(() => PluginLoader.Load(
                [(paths.BundledPluginsDirectory, PluginOrigin.Bundled), (paths.UserPluginsDirectory, PluginOrigin.User)], logger), ct);
            _problems.AddRange(problems);
            foreach (var entry in loaded)
            {
                if (_entries.Any(e => string.Equals(e.Plugin.Info.Id, entry.Plugin.Info.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    logger.LogWarning("Plugin {PluginId} from {Folder} is skipped: the id is taken", entry.Plugin.Info.Id, entry.Folder);
                    _problems.Add(new PluginProblem(entry.Folder!, $"Another plugin already uses the id \"{entry.Plugin.Info.Id}\"."));
                    continue;
                }

                _entries.Add(entry);
            }

            foreach (var entry in _entries.ToList())
            {
                var plugin = entry.Plugin;
                try
                {
                    var host = new PluginHost(plugin.Info.Id, paths, secrets, settings, httpClient, time,
                        loggerFactory.CreateLogger($"Plugin.{plugin.Info.Id}"));
                    await plugin.InitializeAsync(host, ct);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Plugin {PluginId} failed to initialize and is disabled", plugin.Info.Id);
                    _entries.Remove(entry);
                    _problems.Add(new PluginProblem(entry.Folder ?? plugin.Info.Id, e.Message));
                }
            }

            _plugins = _entries.Select(e => e.Plugin).OfType<ISourcePlugin>().ToList();
            _articlePlugins = _entries.Select(e => e.Plugin).OfType<IArticlePlugin>().ToList();
            _presentationPlugins = _entries.Select(e => e.Plugin).OfType<IPresentationPlugin>().ToList();

            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }
}

/// <summary>Services given to one plugin.</summary>
public sealed class PluginHost(
    string pluginId,
    IAppPaths paths,
    ISecretStore secrets,
    ISettingsStore settings,
    HttpClient httpClient,
    TimeProvider time,
    ILogger logger) : IPluginHost
{
    public string DataDirectory { get; } = Directory.CreateDirectory(
        Path.Combine(paths.DataDirectory, "plugin-data", MakeSafe(pluginId))).FullName;

    public ISecretStore Secrets { get; } = new PrefixedSecretStore(secrets, SecretPrefix(pluginId));

    /// <summary>
    /// Prefix of a plugin's names in the application secret store. Secret fields of the plugin settings are stored
    /// under it by their key, so the plugin reads them from <see cref="IPluginHost.Secrets"/>.
    /// </summary>
    public static string SecretPrefix(string pluginId) => $"plugin.{pluginId}.";

    public IPluginLogger Logger { get; } = new PluginLogger(logger);

    public HttpClient HttpClient => httpClient;

    public TimeProvider TimeProvider => time;

    public SettingsValues GetPluginSettings() =>
        settings.Get().PluginSettings.TryGetValue(pluginId, out var values) ? new SettingsValues(values) : SettingsValues.Empty;

    private static string MakeSafe(string id) =>
        string.Concat(id.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_'));

    private sealed class PluginLogger(ILogger logger) : IPluginLogger
    {
        public void Log(PluginLogLevel level, string message, Exception? exception = null)
        {
            var mapped = level switch
            {
                PluginLogLevel.Debug => LogLevel.Debug,
                PluginLogLevel.Warning => LogLevel.Warning,
                PluginLogLevel.Error => LogLevel.Error,
                _ => LogLevel.Information,
            };
#pragma warning disable CA2254 // Plugin messages are free-form
            logger.Log(mapped, exception, message);
#pragma warning restore CA2254
        }
    }
}

/// <summary>Creates the shared HTTP client for sources and article downloads.</summary>
public static class HttpClientFactory
{
    /// <summary>User-Agent sent with every request.</summary>
    public static string UserAgent { get; } =
        $"Mozilla/5.0 (compatible; PaperAi/{typeof(HttpClientFactory).Assembly.GetName().Version?.ToString(3) ?? "0"})";

    /// <summary>
    /// A client with decompression, pooled connections and no global timeout: callers apply their own
    /// per-request timeouts because some feeds respond slowly.
    /// </summary>
    /// <param name="userAgent">
    /// The User-Agent chosen in the settings, read for every request; empty or <c>null</c> means <see cref="UserAgent"/>.
    /// A request that sets its own User-Agent keeps it.
    /// </param>
    public static HttpClient Create(Func<string?>? userAgent = null)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(30),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
        };
        var client = new HttpClient(new UserAgentHandler(userAgent ?? (() => null)) { InnerHandler = handler })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru,en;q=0.8");
        return client;
    }

    /// <summary>Puts the current User-Agent on requests that have none.</summary>
    internal sealed class UserAgentHandler(Func<string?> userAgent) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.Headers.Contains("User-Agent"))
            {
                var value = userAgent();
                request.Headers.TryAddWithoutValidation("User-Agent", string.IsNullOrWhiteSpace(value) ? UserAgent : value.Trim());
            }

            return base.SendAsync(request, ct);
        }
    }
}
