using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;
using PaperAi.UI.Runs;

namespace PaperAi.UI.Tests;

public class RunCoordinatorTests
{
    private static RunOutcome Outcome(RunStatus status, long? issueId = null, string? error = null) =>
        new(1, status, issueId, null, new RunCounters(), error, []);

    private static RunCoordinator Create(RunCoordinator.RunFunc run) =>
        new(run, new FakeTimeProvider(), NullLogger<RunCoordinator>.Instance);

    [Fact]
    public async Task Run_reports_progress_and_keeps_the_outcome()
    {
        var release = new TaskCompletionSource();
        var reported = new TaskCompletionSource();
        var coordinator = Create(async (_, progress, _) =>
        {
            progress!.Report(new RunProgress(RunStage.Analyzing, 2, 5));
            reported.SetResult();
            await release.Task;
            return Outcome(RunStatus.Succeeded, issueId: 7);
        });
        var changes = 0;
        coordinator.Changed += () => Interlocked.Increment(ref changes);

        Assert.True(coordinator.TryStart(new RunOptions(RunTrigger.Manual)));
        await reported.Task;

        Assert.True(coordinator.IsRunning);
        Assert.Equal(new RunProgress(RunStage.Analyzing, 2, 5), coordinator.Progress);
        Assert.Null(coordinator.LastOutcome);

        release.SetResult();
        await coordinator.WhenIdleAsync();

        Assert.False(coordinator.IsRunning);
        Assert.Equal(7, coordinator.LastOutcome!.IssueId);
        Assert.True(changes >= 3);
    }

    [Fact]
    public async Task Only_one_run_at_a_time()
    {
        var release = new TaskCompletionSource();
        var coordinator = Create(async (_, _, _) =>
        {
            await release.Task;
            return Outcome(RunStatus.Empty);
        });

        Assert.True(coordinator.TryStart(new RunOptions(RunTrigger.Manual)));
        Assert.False(coordinator.TryStart(new RunOptions(RunTrigger.Manual)));

        release.SetResult();
        await coordinator.WhenIdleAsync();
        Assert.True(coordinator.TryStart(new RunOptions(RunTrigger.Manual)));
        await coordinator.WhenIdleAsync();
    }

    [Fact]
    public async Task Cancel_reaches_the_run()
    {
        var coordinator = Create(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Outcome(RunStatus.Succeeded);
        });

        coordinator.TryStart(new RunOptions(RunTrigger.Manual));
        coordinator.Cancel();
        Assert.True(coordinator.IsCancelling || !coordinator.IsRunning);
        await coordinator.WhenIdleAsync();

        Assert.Equal(RunStatus.Cancelled, coordinator.LastOutcome!.Status);
    }

    [Fact]
    public async Task Unexpected_errors_become_a_failed_outcome()
    {
        var coordinator = Create((_, _, _) => throw new InvalidOperationException("A run is already in progress."));

        coordinator.TryStart(new RunOptions(RunTrigger.Manual));
        await coordinator.WhenIdleAsync();

        Assert.Equal(RunStatus.Failed, coordinator.LastOutcome!.Status);
        Assert.Equal("A run is already in progress.", coordinator.LastOutcome.Error);

        coordinator.ClearOutcome();
        Assert.Null(coordinator.LastOutcome);
    }
}
