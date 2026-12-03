using Microsoft.Extensions.Logging;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;

namespace PaperAi.UI.Runs;

/// <summary>
/// Runs the pipeline in the background for the interface and keeps its state between screens:
/// the latest progress, the outcome of the last run and cancellation. One run at a time.
/// </summary>
/// <remarks>
/// <see cref="Changed"/> is raised on any thread; components re-render with <c>InvokeAsync(StateHasChanged)</c>
/// and unsubscribe when disposed.
/// </remarks>
public sealed class RunCoordinator : IDisposable
{
    /// <summary>Starts a run; matches <see cref="RunService.RunAsync"/>.</summary>
    internal delegate Task<RunOutcome> RunFunc(RunOptions options, IProgress<RunProgress>? progress, CancellationToken ct);

    private readonly RunFunc _run;
    private readonly TimeProvider _time;
    private readonly ILogger<RunCoordinator> _logger;
    private readonly Lock _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private RunProgress? _progress;
    private RunOutcome? _outcome;
    private RunOptions? _options;
    private DateTimeOffset? _startedAt;

    /// <summary>Creates the coordinator over the application's run service.</summary>
    public RunCoordinator(RunService service, TimeProvider time, ILogger<RunCoordinator> logger)
        : this(service.RunAsync, time, logger)
    {
    }

    internal RunCoordinator(RunFunc run, TimeProvider time, ILogger<RunCoordinator> logger)
    {
        _run = run;
        _time = time;
        _logger = logger;
    }

    /// <summary>Raised when a run starts, reports progress, is asked to stop or finishes. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>Whether a run started here is in progress.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _task is not null;
        }
    }

    /// <summary>Whether the user asked the current run to stop.</summary>
    public bool IsCancelling
    {
        get
        {
            lock (_lock)
                return _cts?.IsCancellationRequested == true;
        }
    }

    /// <summary>Latest progress of the current run; <c>null</c> before the first report.</summary>
    public RunProgress? Progress
    {
        get
        {
            lock (_lock)
                return _progress;
        }
    }

    /// <summary>Options of the current or last run.</summary>
    public RunOptions? Options
    {
        get
        {
            lock (_lock)
                return _options;
        }
    }

    /// <summary>When the current or last run started.</summary>
    public DateTimeOffset? StartedAt
    {
        get
        {
            lock (_lock)
                return _startedAt;
        }
    }

    /// <summary>Outcome of the last finished run started here; <c>null</c> while running or before any run.</summary>
    public RunOutcome? LastOutcome
    {
        get
        {
            lock (_lock)
                return _outcome;
        }
    }

    /// <summary>Starts a run in the background. Returns <c>false</c> when one is already in progress.</summary>
    public bool TryStart(RunOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_lock)
        {
            if (_task is not null)
                return false;
            _cts = new CancellationTokenSource();
            _progress = null;
            _outcome = null;
            _options = options;
            _startedAt = _time.GetUtcNow();
            var token = _cts.Token;
            _task = Task.Run(() => RunAndRecordAsync(options, token), CancellationToken.None);
        }

        RaiseChanged();
        return true;
    }

    /// <summary>Asks the current run to stop. The outcome arrives through <see cref="Changed"/>.</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            if (_cts is null || _cts.IsCancellationRequested)
                return;
            _cts.Cancel();
        }

        RaiseChanged();
    }

    /// <summary>Forgets the outcome of the last run, for example after the user has read it.</summary>
    public void ClearOutcome()
    {
        lock (_lock)
        {
            if (_task is not null || _outcome is null)
                return;
            _outcome = null;
        }

        RaiseChanged();
    }

    /// <summary>Waits for the current run, if any; for tests and shutdown.</summary>
    internal Task WhenIdleAsync()
    {
        lock (_lock)
            return _task ?? Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
            _cts?.Cancel();
    }

    private async Task RunAndRecordAsync(RunOptions options, CancellationToken ct)
    {
        RunOutcome outcome;
        try
        {
            outcome = await _run(options, new ProgressSink(this), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            outcome = new RunOutcome(0, RunStatus.Cancelled, null, null, new RunCounters(), null, []);
        }
        catch (Exception e)
        {
            // RunService records its own failures; this covers errors before the run log entry exists.
            _logger.LogError(e, "The run could not be started");
            outcome = new RunOutcome(0, RunStatus.Failed, null, null, new RunCounters(), e.Message, []);
        }

        lock (_lock)
        {
            _outcome = outcome;
            _task = null;
            _cts?.Dispose();
            _cts = null;
        }

        RaiseChanged();
    }

    private void OnProgress(RunProgress value)
    {
        lock (_lock)
        {
            if (_task is null)
                return;
            _progress = value;
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "A run state subscriber failed");
        }
    }

    /// <summary>Stores progress without capturing a synchronization context.</summary>
    private sealed class ProgressSink(RunCoordinator owner) : IProgress<RunProgress>
    {
        public void Report(RunProgress value) => owner.OnProgress(value);
    }
}
