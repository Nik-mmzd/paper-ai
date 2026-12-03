using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Scheduling;

/// <summary>
/// Starts runs by the schedule while the application is running. A timer looks every
/// <see cref="TickInterval"/> for schedule moments since the last look; the last look is stored, so moments
/// that passed while the application was closed or the computer was asleep are found at the next start.
/// </summary>
/// <remarks>
/// <para>Several moments found at once give one run. A moment found more than <see cref="LateTolerance"/> late
/// counts as missed: it runs only when <see cref="ScheduleSettings.RunMissedOnStartup"/> is on, and not before
/// <see cref="CatchUpDelay"/> after the start or wake-up, so the network has time to come up.</para>
/// <para>When a run is already in progress the moment waits for it to finish. Moments are looked for only
/// after the last look, so rules added later never fire for the past.</para>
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
    private Func<DateTimeOffset, bool>? _tryStartRun;
    private ITimer? _timer;
    private DateTimeOffset? _checkedUntil;
    private DateTimeOffset _persisted = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastCheck;
    private DateTimeOffset _holdMissedUntil;
    private DateTimeOffset? _waitingFor;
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
    /// Starts checking the schedule.
    /// </summary>
    /// <param name="tryStartRun">
    /// Starts a scheduled run for the given moment; returns <c>false</c> when another run is in progress.
    /// Called on a pool thread.
    /// </param>
    public void Start(Func<DateTimeOffset, bool> tryStartRun)
    {
        Attach(tryStartRun);
        _timer = _time.CreateTimer(_ => _ = CheckAsync(CancellationToken.None), null, TimeSpan.Zero, TickInterval);
        _logger.LogInformation("Scheduler started");
    }

    /// <summary>The next scheduled moment after <paramref name="after"/>, or <c>null</c> when the schedule is off or empty.</summary>
    public static DateTimeOffset? NextRun(ScheduleSettings schedule, DateTimeOffset after, TimeZoneInfo zone) =>
        schedule.Enabled ? ScheduleCalendar.Next(schedule.Rules, after, zone) : null;

    /// <summary>Connects the run starter without a timer; tests call <see cref="CheckAsync"/> themselves.</summary>
    internal void Attach(Func<DateTimeOffset, bool> tryStartRun)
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

    /// <summary>Stops the timer and remembers how far the schedule was checked.</summary>
    public async Task StopAsync()
    {
        _timer?.Dispose();
        _timer = null;
        await _gate.WaitAsync();
        try
        {
            _stopped = true;
            if (_checkedUntil is { } until && until > _persisted)
                await _state.SetTimeAsync(AppStateRepository.ScheduleCheckedUntil, until, CancellationToken.None);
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
            // The computer slept (or the clock jumped): let the network come up before a missed run.
            _holdMissedUntil = now + CatchUpDelay;
        }

        _lastCheck = now;
        _checkedUntil ??= await _state.GetTimeAsync(AppStateRepository.ScheduleCheckedUntil, ct);
        if (_checkedUntil is not { } checkedUntil)
        {
            // The very first start: the schedule counts from now.
            await AdvanceAsync(now, persist: true, ct);
            return;
        }

        if (now < checkedUntil)
        {
            // The clock went back. A small step: the moments up to the old time were handled, wait for it again.
            // A large one (the clock was far ahead before): start over from now rather than stop for days.
            if (checkedUntil - now > MaxClockStepBack)
            {
                _logger.LogWarning("The clock went back from {Then:o} to {Now:o}; the schedule continues from now", checkedUntil, now);
                await AdvanceAsync(now, persist: true, ct);
            }

            return;
        }

        var schedule = _settings.Get().Schedule;
        var due = schedule.Enabled ? ScheduleCalendar.Latest(schedule.Rules, checkedUntil, now, _time.LocalTimeZone) : null;
        if (due is not { } moment)
        {
            _waitingFor = null;
            await AdvanceAsync(now, persist: false, ct);
            return;
        }

        var missed = now - moment > LateTolerance;
        if (missed && !schedule.RunMissedOnStartup)
        {
            _logger.LogInformation("The run scheduled for {Moment:o} was missed; catching up is off", moment);
            _waitingFor = null;
            await AdvanceAsync(now, persist: true, ct);
            return;
        }

        if (missed && now < _holdMissedUntil)
        {
            LogWaiting(moment, "Catching up the run missed at {Moment:o} after a short pause");
            return;
        }

        if (_tryStartRun?.Invoke(moment) == true)
        {
            _logger.LogInformation("Scheduled run started for {Moment:o}{Late}", moment, missed ? " (missed, caught up)" : "");
            _waitingFor = null;
            await AdvanceAsync(now, persist: true, ct);
            return;
        }

        LogWaiting(moment, "The run scheduled for {Moment:o} waits for the current run to finish");
    }

    private void LogWaiting(DateTimeOffset moment, string message)
    {
        if (_waitingFor == moment)
            return;
        _waitingFor = moment;
#pragma warning disable CA2254 // The two templates are constants.
        _logger.LogInformation(message, moment);
#pragma warning restore CA2254
    }

    private async Task AdvanceAsync(DateTimeOffset now, bool persist, CancellationToken ct)
    {
        _checkedUntil = now;
        if (!persist && now - _persisted < PersistInterval)
            return;
        await _state.SetTimeAsync(AppStateRepository.ScheduleCheckedUntil, now, ct);
        _persisted = now;
    }
}
