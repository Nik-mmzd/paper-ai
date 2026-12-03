using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Platform;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Runs;

/// <summary>
/// Runs that happen without the user looking at the window: the schedules of the editions start them through the
/// <see cref="RunCoordinator"/>, so the window shows their progress when it is open; when they finish a system
/// notification tells the result. A notification is shown after every scheduled run and after any run that
/// ends while the window is closed to the tray. Clicking it opens the issue. With several editions the notification
/// names the edition.
/// </summary>
public sealed class BackgroundRuns : IDisposable
{
    private readonly RunCoordinator _runs;
    private readonly RunScheduler _scheduler;
    private readonly ISettingsStore _settings;
    private readonly IStringLocalizer<Strings> _l;
    private readonly ILogger<BackgroundRuns> _logger;
    private readonly INotifier? _notifier;
    private readonly IAppWindow? _window;
    private readonly Lock _lock = new();
    private RunOutcome? _handled;
    private bool _started;

    /// <summary>Creates the service; <see cref="Start"/> turns it on.</summary>
    public BackgroundRuns(
        RunCoordinator runs,
        RunScheduler scheduler,
        ISettingsStore settings,
        IStringLocalizer<Strings> localizer,
        ILogger<BackgroundRuns> logger,
        INotifier? notifier = null,
        IAppWindow? window = null)
    {
        _runs = runs;
        _scheduler = scheduler;
        _settings = settings;
        _l = localizer;
        _logger = logger;
        _notifier = notifier;
        _window = window;
    }

    /// <summary>Starts the scheduler and watching runs for notifications.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_started)
                return;
            _started = true;
            _handled = _runs.LastOutcome;
        }

        _runs.Changed += OnRunChanged;
        _scheduler.Start((editionId, _) => _runs.TryStart(new RunOptions(RunTrigger.Scheduled) { EditionId = editionId }));
    }

    /// <summary>
    /// "Collect now" of an edition from outside the window (the tray). Returns <c>false</c> when a run is in progress.
    /// </summary>
    public bool CollectNow(string editionId) => _runs.TryStart(new RunOptions(RunTrigger.Manual) { EditionId = editionId });

    /// <summary>Stops the scheduler and remembers its state; call before exit.</summary>
    public Task StopAsync()
    {
        _runs.Changed -= OnRunChanged;
        return _scheduler.StopAsync();
    }

    /// <inheritdoc />
    public void Dispose() => _runs.Changed -= OnRunChanged;

    private void OnRunChanged()
    {
        if (_runs.IsRunning || _runs.LastOutcome is not { } outcome)
            return;
        lock (_lock)
        {
            if (ReferenceEquals(outcome, _handled))
                return;
            _handled = outcome;
        }

        try
        {
            var trigger = _runs.Options?.Trigger;
            if (trigger != RunTrigger.Scheduled && _window?.IsVisible != false)
                return;
            var withEdition = _settings.Get().Editions.Count > 1;
            if (_notifier is null || RunNotice.For(_l, outcome, withEdition) is not { } notice)
                return;

            var issueId = outcome.IssueId;
            var window = _window;
            _notifier.Notify(notice.Title, notice.Message, notice.Kind, window is null ? null : () => window.ShowIssue(issueId));
            _logger.LogInformation("Notified about run {RunId}: {Title}", outcome.RunId, notice.Title);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Could not show the notification about run {RunId}", outcome.RunId);
        }
    }
}
