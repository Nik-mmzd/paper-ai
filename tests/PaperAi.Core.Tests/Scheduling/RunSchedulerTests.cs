using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Scheduling;

public sealed class RunSchedulerTests : IDisposable
{
    // Thursday 3 December 2026, 09:00 UTC; the local zone is UTC.
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly TestClock _time = new(Start);
    private readonly JsonSettingsStore _settings;
    private readonly AppStateRepository _state;
    private readonly List<DateTimeOffset> _started = [];

    public RunSchedulerTests()
    {
        _settings = new JsonSettingsStore(_temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance, CultureInfo.InvariantCulture);
        var db = new Database(_temp.Combine("paperai.db"), NullLogger<Database>.Instance);
        db.MigrateAsync(CancellationToken.None).GetAwaiter().GetResult();
        _state = new AppStateRepository(db);
    }

    /// <summary>Whether the fake run starter accepts a run; <c>false</c> imitates a run in progress.</summary>
    private bool Accept { get; set; } = true;

    public void Dispose() => _temp.Dispose();

    private async Task ScheduleAsync(bool runMissed = true, bool enabled = true, params string[] times)
    {
        var s = _settings.Get();
        s.Schedule.Enabled = enabled;
        s.Schedule.RunMissedOnStartup = runMissed;
        s.Schedule.Rules = times.Select(t => new ScheduleRule { Time = t }).ToList();
        await _settings.SaveAsync(s, CancellationToken.None);
    }

    private RunScheduler NewScheduler()
    {
        var scheduler = new RunScheduler(_settings, _state, _time, NullLogger<RunScheduler>.Instance);
        scheduler.Attach(moment =>
        {
            if (!Accept)
                return false;
            _started.Add(moment);
            return true;
        });
        return scheduler;
    }

    private async Task AtAsync(RunScheduler scheduler, DateTimeOffset when)
    {
        _time.SetUtcNow(when);
        await scheduler.CheckAsync(CancellationToken.None);
    }

    private static DateTimeOffset Dec(int day, int hour, int minute = 0, int second = 0) => new(2026, 12, day, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public async Task Runs_at_the_scheduled_time_once()
    {
        await ScheduleAsync(times: "08:00");
        var scheduler = NewScheduler();

        await AtAsync(scheduler, Start);               // first start: today's 08:00 is in the past and does not count
        await AtAsync(scheduler, Dec(4, 7, 59, 30));
        Assert.Empty(_started);

        await AtAsync(scheduler, Dec(4, 8, 0, 10));
        await AtAsync(scheduler, Dec(4, 8, 0, 40));

        Assert.Equal([Dec(4, 8)], _started);
    }

    [Fact]
    public async Task A_busy_moment_waits_for_the_current_run()
    {
        await ScheduleAsync(times: "08:00");
        var scheduler = NewScheduler();
        await AtAsync(scheduler, Start);

        Accept = false;
        await AtAsync(scheduler, Dec(4, 8, 0, 10));
        await AtAsync(scheduler, Dec(4, 8, 0, 40));
        Assert.Empty(_started);

        Accept = true;
        await AtAsync(scheduler, Dec(4, 8, 1, 10));

        Assert.Equal([Dec(4, 8)], _started);
    }

    [Fact]
    public async Task A_run_missed_while_closed_is_caught_up_after_a_pause()
    {
        await ScheduleAsync(times: ["08:00", "12:00"]);
        var first = NewScheduler();
        await AtAsync(first, Start);
        await first.StopAsync();

        // The program was closed until Friday 13:00: Friday's 08:00 and 12:00 were missed, one run catches up.
        _time.SetUtcNow(Dec(4, 13));
        var second = NewScheduler();
        await second.CheckAsync(CancellationToken.None);
        Assert.Empty(_started);

        await AtAsync(second, Dec(4, 13) + RunScheduler.CatchUpDelay);
        await AtAsync(second, Dec(4, 13, 2));

        Assert.Equal([Dec(4, 12)], _started);
    }

    [Fact]
    public async Task A_missed_run_is_skipped_when_catching_up_is_off()
    {
        await ScheduleAsync(runMissed: false, times: "08:00");
        var first = NewScheduler();
        await AtAsync(first, Start);
        await first.StopAsync();

        _time.SetUtcNow(Dec(4, 13));
        var second = NewScheduler();
        await second.CheckAsync(CancellationToken.None);
        await AtAsync(second, Dec(4, 13, 5));
        Assert.Empty(_started);

        await AtAsync(second, Dec(5, 8, 0, 15));
        Assert.Equal([Dec(5, 8)], _started);
    }

    [Fact]
    public async Task A_slightly_late_start_is_not_a_missed_run()
    {
        await ScheduleAsync(runMissed: false, times: "08:00");
        var first = NewScheduler();
        await AtAsync(first, Start);
        await first.StopAsync();

        // Started five minutes after the scheduled time: on time enough, runs at once.
        _time.SetUtcNow(Dec(4, 8, 5));
        var second = NewScheduler();
        await second.CheckAsync(CancellationToken.None);

        Assert.Equal([Dec(4, 8)], _started);
    }

    [Fact]
    public async Task Waking_up_from_sleep_pauses_before_a_missed_run()
    {
        await ScheduleAsync(times: "08:00");
        var scheduler = NewScheduler();
        await AtAsync(scheduler, Start);
        await AtAsync(scheduler, Dec(4, 7, 50));

        // No checks while asleep; woke at 09:00.
        await AtAsync(scheduler, Dec(4, 9));
        Assert.Empty(_started);

        await AtAsync(scheduler, Dec(4, 9, 1));
        Assert.Equal([Dec(4, 8)], _started);
    }

    [Fact]
    public async Task Turning_the_schedule_on_does_not_fire_for_the_past()
    {
        await ScheduleAsync(enabled: false, times: "08:00");
        var scheduler = NewScheduler();
        await AtAsync(scheduler, Start);
        await AtAsync(scheduler, Dec(4, 8, 0, 10));
        Assert.Empty(_started);

        await ScheduleAsync(enabled: true, times: "08:00");
        await AtAsync(scheduler, Dec(4, 8, 0, 40));
        Assert.Empty(_started);

        await AtAsync(scheduler, Dec(5, 8, 0, 10));
        Assert.Equal([Dec(5, 8)], _started);
    }

    [Fact]
    public async Task The_clock_going_back_does_not_repeat_runs()
    {
        await ScheduleAsync(times: "08:00");
        var scheduler = NewScheduler();
        await AtAsync(scheduler, Start);
        await AtAsync(scheduler, Dec(4, 8, 0, 10));
        Assert.Single(_started);

        await AtAsync(scheduler, Dec(4, 7));
        await AtAsync(scheduler, Dec(4, 7, 30));
        await AtAsync(scheduler, Dec(4, 8, 0, 10));

        Assert.Single(_started);
    }

    [Fact]
    public async Task A_clock_that_was_far_ahead_does_not_stop_the_schedule()
    {
        await ScheduleAsync(times: "08:00");
        var scheduler = NewScheduler();
        await AtAsync(scheduler, Dec(20, 9));     // the clock was wrong by two weeks
        await AtAsync(scheduler, Dec(4, 7));      // corrected

        await AtAsync(scheduler, Dec(4, 8, 0, 10));

        Assert.Equal([Dec(4, 8)], _started);
    }

    [Fact]
    public void Next_run_is_shown_only_for_an_enabled_schedule()
    {
        var schedule = new ScheduleSettings { Enabled = true, Rules = [new ScheduleRule { Time = "08:00" }] };

        Assert.Equal(Dec(4, 8), RunScheduler.NextRun(schedule, Start, TimeZoneInfo.Utc));
        schedule.Enabled = false;
        Assert.Null(RunScheduler.NextRun(schedule, Start, TimeZoneInfo.Utc));
    }
}

/// <summary>A clock that can also go back, unlike <c>FakeTimeProvider</c>; local time is UTC. No timers.</summary>
internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _now;

    public void SetUtcNow(DateTimeOffset value) => _now = value;
}
