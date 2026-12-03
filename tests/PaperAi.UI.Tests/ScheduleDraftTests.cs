using System.Globalization;
using PaperAi.Core.Settings;
using PaperAi.UI.Forms;

namespace PaperAi.UI.Tests;

public class ScheduleDraftTests
{
    [Fact]
    public void Turning_on_an_empty_schedule_adds_a_daily_morning_time()
    {
        var draft = ScheduleDraft.From(new ScheduleSettings());

        draft.SetEnabled(true);

        var rule = Assert.Single(draft.Rules);
        Assert.Equal("07:00", rule.Time);
        Assert.Equal(7, rule.Days.Count);
        Assert.Equal("18:00", draft.AddRule().Time);
    }

    [Fact]
    public void Round_trip_keeps_rules_and_drops_invalid_ones()
    {
        var settings = new ScheduleSettings
        {
            Enabled = true,
            RunMissedOnStartup = false,
            Rules = [new ScheduleRule { Time = "08:15", Days = [DayOfWeek.Saturday, DayOfWeek.Monday] }],
        };
        var draft = ScheduleDraft.From(settings);
        Assert.Equal(draft.Snapshot(), ScheduleDraft.From(settings).Snapshot());

        draft.AddRule().Days.Clear();
        Assert.True(draft.HasInvalidRules);
        draft.Rules[0].Toggle(DayOfWeek.Monday);
        draft.Rules[0].Time = "9:30";

        var saved = new ScheduleSettings();
        draft.ApplyTo(saved);

        Assert.True(saved.Enabled);
        Assert.False(saved.RunMissedOnStartup);
        var rule = Assert.Single(saved.Rules);
        Assert.Equal("09:30", rule.Time);
        Assert.Equal([DayOfWeek.Saturday], rule.Days);
    }

    [Fact]
    public void Next_run_follows_the_draft()
    {
        var draft = ScheduleDraft.From(new ScheduleSettings());
        var now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        Assert.Null(draft.NextRun(now, TimeZoneInfo.Utc));

        draft.SetEnabled(true);

        Assert.Equal(new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero), draft.NextRun(now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Week_starts_as_the_culture_says()
    {
        Assert.Equal(DayOfWeek.Monday, ScheduleDraft.WeekOrder(CultureInfo.GetCultureInfo("ru-RU"))[0]);
        Assert.Equal(DayOfWeek.Sunday, ScheduleDraft.WeekOrder(CultureInfo.GetCultureInfo("en-US"))[0]);
        Assert.Equal(7, ScheduleDraft.WeekOrder(CultureInfo.GetCultureInfo("en-US")).Distinct().Count());
        Assert.Equal("Пн", ScheduleDraft.ShortDayName(DayOfWeek.Monday, CultureInfo.GetCultureInfo("ru-RU")));
        Assert.Equal("Mon", ScheduleDraft.ShortDayName(DayOfWeek.Monday, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void Issue_requests_wait_for_the_interface()
    {
        var navigation = new IssueNavigation();
        var raised = 0;
        navigation.Requested += () => raised++;

        Assert.False(navigation.TryTake(out _));
        navigation.Request(5);
        navigation.Request(6);

        Assert.Equal(2, raised);
        Assert.True(navigation.TryTake(out var id));
        Assert.Equal(6, id);
        Assert.False(navigation.TryTake(out _));
        Assert.Equal("?issue=6", IssueNavigation.Address(6));
        Assert.Equal("", IssueNavigation.Address(null));
    }
}
