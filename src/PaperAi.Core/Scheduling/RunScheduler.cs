using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Scheduling;

/// <summary>
/// Starts runs by the schedules of the editions while the application is running. A timer looks every
/// <see cref="TickInterval"/> for schedule moments since the last look; the last look is stored for every edition, so
/// moments that passed while the application was closed or the computer was asleep are found at the next start.
/// </summary>
/// <remarks>
/// <para>Several moments of an edition found at once give one run. A moment found more than <see cref="LateTolerance"/>
/// late counts as missed: it runs only when <see cref="GeneralSettings.RunMissedOnStartup"/> is on, and not before
/// <see cref="CatchUpDelay"/> after the start or wake-up, so the network has time to come up.</para>
/// <para>One run goes at a time. When a run is in progress, a due moment waits for it to finish; so editions due at the
/// same time run one after another, in the order of the editions. A moment found on time stays on time while it waits.
/// Moments are looked for only after the last look, so rules and editions added later never fire for the past.</para>
/// </remarks>
public sealed class RunScheduler : IDisposable
{
    /// <summary>How often the schedule is checked.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    /// <summary>A moment found later than this is a missed one.</summary>
    public static readonly TimeSpan LateTolerance = TimeSpan.FromMinutes(10);

    /// <summary>Pause after the start or wake-up before a missed run.</summary>
    public static readonly TimeSpan CatchUpDelay = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan PersistInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxClockStepBack = TimeSpan.FromDays(1);

    private readonly ISettingsStore _settings;
    private readonly AppStateRepository _state;
    private readonly TimeProvider _time;
    private readonly ILogger<RunScheduler> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, EditionState> _editions = new(StringComparer.Ordinal);
    private Func<string, DateTimeOffset, bool>? _tryStartRun;
    private ITimer? _timer;
    private DateTimeOffset? _lastCheck;
    private DateTimeOffset _holdMissedUntil;
    private bool _stopped;

    /// <summary>Creates the scheduler; nothing runs until <see cref="Start"/>.</summary>
    public RunScheduler(ISettingsStore settings, AppStateRepository state, TimeProvider time, ILogger<RunScheduler> logger)
    {
        _settings = settings;
        _state = state;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Starts checking the schedules.
    /// </summary>
    /// <param name="tryStartRun">
    /// Starts a scheduled run of the edition (by id) for the given moment; returns <c>false</c> when another run is in
    /// progress. Called on a pool thread.
    /// </param>
    public void Start(Func<string, DateTimeOffset, bool> tryStartRun)
    {
        Attach(tryStartRun);
        _timer = _time.CreateTimer(_ => _ = CheckAsync(CancellationToken.None), null, TimeSpan.Zero, TickInterval);
        _logger.LogInformation("Scheduler started");
    }

    /// <summary>The next scheduled moment after <paramref name="after"/>, or <c>null</c> when the schedule is off or empty.</summary>
    public static DateTimeOffset? NextRun(ScheduleSettings schedule, DateTimeOffset after, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule.Enabled ? ScheduleCalendar.Next(schedule.Rules, after, zone) : null;
    }

    /// <summary>Connects the run starter without a timer; tests call <see cref="CheckAsync"/> themselves.</summary>
    internal void Attach(Func<string, DateTimeOffset, bool> tryStartRun)
    {
        _tryStartRun = tryStartRun;
        _holdMissedUntil = _time.GetUtcNow() + CatchUpDelay;
    }

    /// <summary>Looks for due moments once. Overlapping calls are skipped.</summary>
    internal async Task CheckAsync(CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct))
            return;
        try
        {
            if (!_stopped)
                await CheckCoreAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Schedule check failed");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stops the timer and remembers how far the schedules were checked.</summary>
    public async Task StopAsync()
    {
        _timer?.Dispose();
        _timer = null;
        await _gate.WaitAsync();
        try
        {
            _stopped = true;
            foreach (var (id, state) in _editions)
            {
                if (state.CheckedUntil is { } until && until > state.Persisted)
                    await _state.SetTimeAsync(AppStateRepository.ScheduleCheckedUntil(id), until, CancellationToken.None);
            }
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not store the schedule state");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private async Task CheckCoreAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_lastCheck is { } last && now - last > TickInterval * 3)
        {
            // The computer slept (or the clock jumped): let the network come up before a missed run. A moment that was
            // waiting for another run is judged again: after the sleep it may be a missed one.
            _holdMissedUntil = now + CatchUpDelay;
            foreach (var state in _editions.Values)
                state.Waiting = null;
        }

        _lastCheck = now;
        var settings = _settings.Get();
        foreach (var edition in settings.Editions)
            await CheckEditionAsync(edition, settings.General.RunMissedOnStartup, now, ct);

        // A deleted edition is forgotten; its stored state goes with it.
        foreach (var gone in _editions.Keys.Where(id => settings.FindEdition(id) is null).ToList())
            _editions.Remove(gone);
    }

    private async Task CheckEditionAsync(Edition edition, bool runMissed, DateTimeOffset now, CancellationToken ct)
    {
        if (!_editions.TryGetValue(edition.Id, out var state))
            _editions[edition.Id] = state = new EditionState();

        state.CheckedUntil ??= await _state.GetTimeAsync(AppStateRepository.ScheduleCheckedUntil(edition.Id), ct);
        if (state.CheckedUntil is not { } checkedUntil)
        {
            // The very first look at this edition: its schedule counts from now.
            await AdvanceAsync(edition.Id, state, now, persist: true, ct);
            return;
        }

        if (now < checkedUntil)
        {
            // The clock went back. A small step: the moments up to the old time were handled, wait for it again.
            // A large one (the clock was far ahead before): start over from now rather than stop for days.
            if (checkedUntil - now > MaxClockStepBack)
            {
                _logger.LogWarning("The clock went back from {Then:o} to {Now:o}; the schedule of {Edition} continues from now",
                    checkedUntil, now, edition.Name);
                await AdvanceAsync(edition.Id, state, now, persist: true, ct);
            }

            return;
        }

        var schedule = edition.Schedule;
        var due = schedule.Enabled ? ScheduleCalendar.Latest(schedule.Rules, checkedUntil, now, _time.LocalTimeZone) : null;
        if (due is not { } moment)
        {
            state.Waiting = null;
            await AdvanceAsync(edition.Id, state, now, persist: false, ct);
            return;
        }

        // Lateness counts from when the moment was found: one found on time and waiting for another run is not missed.
        if (state.Waiting?.Moment != moment)
            state.Waiting = new WaitingMoment(moment, Missed: now - moment > LateTolerance);
        var missed = state.Waiting.Missed;
        if (missed && !runMissed)
        {
            _logger.LogInformation("The run of {Edition} scheduled for {Moment:o} was missed; catching up is off", edition.Name, moment);
            state.Waiting = null;
            await AdvanceAsync(edition.Id, state, now, persist: true, ct);
            return;
        }

        if (missed && now < _holdMissedUntil)
        {
            LogWaiting(state, "Catching up the run of {Edition} missed at {Moment:o} after a short pause", edition.Name);
            return;
        }

        if (_tryStartRun?.Invoke(edition.Id, moment) == true)
        {
            _logger.LogInformation("Scheduled run of {Edition} started for {Moment:o}{Late}", edition.Name, moment, missed ? " (missed, caught up)" : "");
            state.Waiting = null;
            await AdvanceAsync(edition.Id, state, now, persist: true, ct);
            return;
        }

        LogWaiting(state, "The run of {Edition} scheduled for {Moment:o} waits for the current run to finish", edition.Name);
    }

    private void LogWaiting(EditionState state, string message, string edition)
    {
        if (state.Waiting is not { Logged: false } waiting)
            return;
        state.Waiting = waiting with { Logged = true };
#pragma warning disable CA2254 // The two templates are constants.
        _logger.LogInformation(message, edition, waiting.Moment);
#pragma warning restore CA2254
    }

    private async Task AdvanceAsync(string editionId, EditionState state, DateTimeOffset now, bool persist, CancellationToken ct)
    {
        state.CheckedUntil = now;
        if (!persist && now - state.Persisted < PersistInterval)
            return;
        await _state.SetTimeAsync(AppStateRepository.ScheduleCheckedUntil(editionId), now, ct);
        state.Persisted = now;
    }

    /// <summary>How far the schedule of an edition was looked through, and the moment that waits to run.</summary>
    private sealed class EditionState
    {
        public DateTimeOffset? CheckedUntil { get; set; }

        public DateTimeOffset Persisted { get; set; } = DateTimeOffset.MinValue;

        public WaitingMoment? Waiting { get; set; }
    }

    /// <summary>A due moment that has not started yet.</summary>
    /// <param name="Moment">The scheduled moment.</param>
    /// <param name="Missed">It was found late (the computer was off or asleep).</param>
    /// <param name="Logged">The wait was written to the log.</param>
    private sealed record WaitingMoment(DateTimeOffset Moment, bool Missed, bool Logged = false);
}
