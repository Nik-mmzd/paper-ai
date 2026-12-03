using System.Text.Json;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Updates;

/// <summary>A newer release of the application or of a plugin.</summary>
/// <param name="PluginId">The plugin, or <c>null</c> for the application itself.</param>
/// <param name="CurrentVersion">The running version.</param>
/// <param name="LatestVersion">The newer version.</param>
/// <param name="Url">Where to download it.</param>
public sealed record AvailableUpdate(string? PluginId, string CurrentVersion, string LatestVersion, string Url);

/// <summary>Outcome of one check.</summary>
/// <param name="CheckedAt">When it ran.</param>
/// <param name="Updates">Newer versions found.</param>
/// <param name="Failed">Whether some repository could not be asked; the updates found are still valid.</param>
public sealed record UpdateCheckResult(DateTimeOffset CheckedAt, IReadOnlyList<AvailableUpdate> Updates, bool Failed)
{
    /// <summary>The newer version of the application, if any.</summary>
    public AvailableUpdate? Application => Updates.FirstOrDefault(u => u.PluginId is null);

    /// <summary>The newer version of a plugin, if any.</summary>
    public AvailableUpdate? ForPlugin(string pluginId) =>
        Updates.FirstOrDefault(u => string.Equals(u.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Once a day asks GitHub for the latest releases of the application and of plugins that name their repository,
/// and remembers the answer between starts. Can be turned off in the settings. Never downloads anything.
/// </summary>
public sealed class UpdateChecker(
    IReleaseSource releases,
    ISourceCatalog catalog,
    AppStateRepository state,
    ISettingsStore settings,
    TimeProvider time,
    ILogger<UpdateChecker> logger)
{
    /// <summary>How often the check runs.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private const string StateKey = "updates.last_check";
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Tick = TimeSpan.FromHours(1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private UpdateCheckResult? _last;

    /// <summary>The latest check, including one from an earlier start.</summary>
    public UpdateCheckResult? Last => Volatile.Read(ref _last);

    /// <summary>Raised after a check. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>Starts checking in the background: a minute after start, then whenever a day has passed.</summary>
    public void Start()
    {
        if (_loop is not null)
            return;
        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_stop.Token));
    }

    /// <summary>Stops the background checks.</summary>
    public async Task StopAsync()
    {
        if (_stop is null || _loop is null)
            return;
        await _stop.CancelAsync();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Reads the result of an earlier check from the database.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        if (Last is not null)
            return;
        try
        {
            var json = await state.GetAsync(StateKey, ct);
            if (json is not null && JsonSerializer.Deserialize<UpdateCheckResult>(json, JsonOptions) is { } stored)
            {
                Interlocked.CompareExchange(ref _last, stored, null);
                Changed?.Invoke();
            }
        }
        catch (JsonException e)
        {
            logger.LogWarning(e, "The stored update check could not be read");
        }
    }

    /// <summary>Asks for the latest releases now, whatever the settings say.</summary>
    public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await catalog.InitializeAsync(ct);
            var updates = new List<AvailableUpdate>();
            var failed = false;

            async Task CheckAsync(string? pluginId, string repository, string current)
            {
                try
                {
                    if (await releases.GetLatestAsync(repository, ct) is { } latest && VersionText.IsNewer(latest.Version, current))
                        updates.Add(new AvailableUpdate(pluginId, current, latest.Version, latest.Url));
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    failed = true;
                    logger.LogWarning("Could not check {Repository} for updates: {Error}", repository, e.Message);
                }
            }

            await CheckAsync(null, ProjectLinks.Repository, VersionText.Application);
            foreach (var plugin in catalog.Entries.Select(e => e.Plugin))
            {
                if (plugin.Info.UpdateRepository is { } repository && GitHubReleaseSource.IsRepository(repository))
                    await CheckAsync(plugin.Info.Id, repository, plugin.Info.Version);
            }

            var result = new UpdateCheckResult(time.GetUtcNow(), updates, failed);
            Volatile.Write(ref _last, result);
            await state.SetAsync(StateKey, JsonSerializer.Serialize(result, JsonOptions), CancellationToken.None);
            logger.LogInformation("Update check done: {Count} newer version(s){Failed}", updates.Count, failed ? ", some checks failed" : "");
            Changed?.Invoke();
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Whether a scheduled check is due: a day after the last one, or an hour after one that failed.</summary>
    public bool IsDue() =>
        settings.Get().General.CheckForUpdates
        && (Last is not { } last || time.GetUtcNow() - last.CheckedAt >= (last.Failed ? Tick : Interval));

    private async Task LoopAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        await Task.Delay(FirstDelay, time, ct);
        while (!ct.IsCancellationRequested)
        {
            if (IsDue())
            {
                try
                {
                    await CheckNowAsync(ct);
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning(e, "Update check failed");
                }
            }

            await Task.Delay(Tick, time, ct);
        }
    }
}
