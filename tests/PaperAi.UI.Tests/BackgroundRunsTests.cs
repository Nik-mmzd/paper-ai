using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Output;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Platform;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Storage;
using PaperAi.UI.Runs;

namespace PaperAi.UI.Tests;

public sealed class BackgroundRunsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "paperai-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeNotifier _notifier = new();
    private readonly FakeWindow _window = new();
    private readonly RunCoordinator _runs;
    private readonly BackgroundRuns _background;
    private TaskCompletionSource<RunOutcome> _next = new();

    public BackgroundRunsTests()
    {
        Directory.CreateDirectory(_folder);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        var db = new Database(Path.Combine(_folder, "paperai.db"), NullLogger<Database>.Instance);
        db.MigrateAsync(CancellationToken.None).GetAwaiter().GetResult();
        var settings = new FakeSettingsStore();
        var scheduler = new RunScheduler(settings, new AppStateRepository(db), time, NullLogger<RunScheduler>.Instance);
        _runs = new RunCoordinator((_, _, _) => _next.Task, time, NullLogger<RunCoordinator>.Instance);
        _background = new BackgroundRuns(_runs, scheduler, settings, Ui.Localizer("en"), NullLogger<BackgroundRuns>.Instance, _notifier, _window);
        _background.Start();
    }

    public void Dispose()
    {
        _background.StopAsync().GetAwaiter().GetResult();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static RunOutcome Succeeded(long issueId, params OutputResult[] outputs) =>
        new(1, RunStatus.Succeeded, issueId, null, new RunCounters { Notes = 4 }, null, outputs);

    private async Task FinishAsync(RunTrigger trigger, RunOutcome outcome)
    {
        _next = new TaskCompletionSource<RunOutcome>();
        Assert.True(_runs.TryStart(new RunOptions(trigger)));
        _next.SetResult(outcome);
        await _runs.WhenIdleAsync();
    }

    [Fact]
    public async Task A_scheduled_run_is_always_announced_and_the_click_opens_the_issue()
    {
        _window.IsVisible = true;

        await FinishAsync(RunTrigger.Scheduled, Succeeded(12));

        var shown = Assert.Single(_notifier.Shown);
        Assert.Equal("Issue No. 12 is ready", shown.Title);
        Assert.Equal(NotificationKind.Info, shown.Kind);
        shown.OnClick!();
        Assert.Equal([(long?)12], _window.Opened);
    }

    [Fact]
    public async Task A_manual_run_is_announced_only_when_the_window_is_closed()
    {
        _window.IsVisible = true;
        await FinishAsync(RunTrigger.Manual, Succeeded(3));
        Assert.Empty(_notifier.Shown);

        _window.IsVisible = false;
        await FinishAsync(RunTrigger.Manual, Succeeded(4));
        Assert.Equal("Issue No. 4 is ready", Assert.Single(_notifier.Shown).Title);
    }

    [Fact]
    public async Task Cancelled_runs_are_not_announced()
    {
        await FinishAsync(RunTrigger.Scheduled, new RunOutcome(1, RunStatus.Cancelled, null, null, new RunCounters(), null, []));

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public async Task Collect_now_starts_a_manual_run_unless_one_is_in_progress()
    {
        _next = new TaskCompletionSource<RunOutcome>();

        Assert.True(_background.CollectNow("main"));
        Assert.Equal(RunTrigger.Manual, _runs.Options!.Trigger);
        Assert.Equal("main", _runs.Options.EditionId);
        Assert.False(_background.CollectNow("main"));

        _next.SetResult(new RunOutcome(1, RunStatus.Empty, null, null, new RunCounters { Sources = 1 }, null, []));
        await _runs.WhenIdleAsync();
    }

    private sealed class FakeNotifier : INotifier
    {
        public List<(string Title, string Message, NotificationKind Kind, Action? OnClick)> Shown { get; } = [];

        public void Notify(string title, string message, NotificationKind kind, Action? onClick) => Shown.Add((title, message, kind, onClick));
    }

    private sealed class FakeWindow : IAppWindow
    {
        public bool IsVisible { get; set; }

        public List<long?> Opened { get; } = [];

        public void ShowIssue(long? issueId) => Opened.Add(issueId);

        public void Exit()
        {
        }
    }
}
