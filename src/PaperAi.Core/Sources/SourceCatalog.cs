using System.Net;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Plugins;

namespace PaperAi.Core.Sources;

/// <summary>Loaded source plugins.</summary>
public interface ISourceCatalog
{
    /// <summary>All initialized plugins.</summary>
    IReadOnlyList<ISourcePlugin> Plugins { get; }

    /// <summary>Returns the plugin with the id, or <c>null</c>.</summary>
    ISourcePlugin? Find(string pluginId);

    /// <summary>Initializes the plugins once; later calls return immediately.</summary>
    Task InitializeAsync(CancellationToken ct);
}

/// <summary>
/// Catalog of plugins compiled into the application. Loading external plugin folders comes with milestone 4
/// and will add to the same list.
/// </summary>
public sealed class SourceCatalog(
    IEnumerable<ISourcePlugin> plugins,
    IAppPaths paths,
    ISecretStore secrets,
    ISettingsStore settings,
    HttpClient httpClient,
    TimeProvider time,
    ILoggerFactory loggerFactory) : ISourceCatalog
{
    private readonly List<ISourcePlugin> _plugins = plugins.ToList();
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    /// <inheritdoc />
    public IReadOnlyList<ISourcePlugin> Plugins => _plugins;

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
            foreach (var plugin in _plugins.ToList())
            {
                try
                {
                    var host = new PluginHost(plugin.Info.Id, paths, secrets, settings, httpClient, time,
                        loggerFactory.CreateLogger($"Plugin.{plugin.Info.Id}"));
                    await plugin.InitializeAsync(host, ct);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Plugin {PluginId} failed to initialize and is disabled", plugin.Info.Id);
                    _plugins.Remove(plugin);
                }
            }

            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }
}

/// <summary>Services given to one plugin.</summary>
internal sealed class PluginHost(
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

    public ISecretStore Secrets { get; } = new PrefixedSecretStore(secrets, $"plugin.{pluginId}.");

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
    public static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(30),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru,en;q=0.8");
        return client;
    }
}
