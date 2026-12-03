using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Tests.Scheduling;

public class ScheduleCalendarTests
{
    private static readonly TimeZoneInfo Moscow = TimeZoneInfo.CreateCustomTimeZone("Test/Moscow", TimeSpan.FromHours(3), "Test/Moscow", "MSK");

    /// <summary>A zone like Central Europe: +1, summer time +2 from the last Sunday of March 02:00 to the last Sunday of October 03:00.</summary>
    private static readonly TimeZoneInfo Europe = TimeZoneInfo.CreateCustomTimeZone(
        "Test/Europe", TimeSpan.FromHours(1), "Test/Europe", "CET", "CEST",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);

    private static ScheduleRule Rule(string time, params DayOfWeek[] days) =>
        new() { Time = time, Days = days.Length == 0 ? [.. Enum.GetValues<DayOfWeek>()] : [.. days] };

    private static DateTimeOffset Local(int month, int day, int hour, int minute, TimeZoneInfo zone)
    {
        var local = new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    [Fact]
    public void Occurrences_follow_the_days_of_the_week()
    {
        // Friday 4 December 2026 06:00 to Monday 7 December 08:00, Moscow time.
        var found = ScheduleCalendar.Occurrences([Rule("07:00", Weekdays)], Local(12, 4, 6, 0, Moscow), Local(12, 7, 8, 0, Moscow), Moscow);

        Assert.Equal([Local(12, 4, 7, 0, Moscow), Local(12, 7, 7, 0, Moscow)], found);
        Assert.All(found, m => Assert.Equal(TimeSpan.Zero, m.Offset));
    }

    [Fact]
    public void Interval_excludes_its_start_and_includes_its_end()
    {
        var seven = Local(12, 4, 7, 0, Moscow);
        var rules = new[] { Rule("07:00") };

        Assert.Empty(ScheduleCalendar.Occurrences(rules, seven, seven.AddHours(1), Moscow));
        Assert.Equal([seven], ScheduleCalendar.Occurrences(rules, seven.AddHours(-1), seven, Moscow));
    }

    [Fact]
    public void Next_and_latest_moments()
    {
        var rules = new[] { Rule("07:00", Weekdays), Rule("18:30", DayOfWeek.Saturday) };

        Assert.Equal(Local(12, 5, 18, 30, Moscow), ScheduleCalendar.Next(rules, Local(12, 4, 7, 0, Moscow), Moscow));
        Assert.Equal(Local(12, 7, 7, 0, Moscow), ScheduleCalendar.Next(rules, Local(12, 5, 18, 30, Moscow), Moscow));
        Assert.Equal(Local(12, 5, 18, 30, Moscow), ScheduleCalendar.Latest(rules, Local(12, 1, 0, 0, Moscow), Local(12, 6, 23, 0, Moscow), Moscow));
    }

    [Fact]
    public void Rules_without_days_or_time_never_fire()
    {
        var after = Local(12, 4, 0, 0, Moscow);

        Assert.Null(ScheduleCalendar.Next([], after, Moscow));
        Assert.Null(ScheduleCalendar.Next([new ScheduleRule { Time = "07:00", Days = [] }], after, Moscow));
        Assert.Null(ScheduleCalendar.Next([new ScheduleRule { Time = "25:00" }], after, Moscow));
    }

    [Fact]
    public void A_time_skipped_by_summer_time_moves_forward()
    {
        // 29 March 2026: 02:00 jumps to 03:00, so 02:30 becomes 03:30 summer time.
        var found = ScheduleCalendar.Occurrences([Rule("02:30")], new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 29, 12, 0, 0, TimeSpan.Zero), Europe);

        Assert.Equal([new DateTimeOffset(2026, 3, 29, 1, 30, 0, TimeSpan.Zero)], found);
    }

    [Fact]
    public void A_time_repeated_by_winter_time_runs_once()
    {
        // 25 October 2026: 03:00 goes back to 02:00, so 02:30 happens twice; the first one counts.
        var found = ScheduleCalendar.Occurrences([Rule("02:30")], new DateTimeOffset(2026, 10, 24, 23, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero), Europe);

        Assert.Equal([new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero)], found);
    }

    [Theory]
    [InlineData("7:00", true, "07:00")]
    [InlineData("07:05", true, "07:05")]
    [InlineData(" 18:30 ", true, "18:30")]
    [InlineData("23:59:00", true, "23:59")]
    [InlineData("24:00", false, null)]
    [InlineData("7.00", false, null)]
    [InlineData("", false, null)]
    [InlineData(null, false, null)]
    public void Parses_times(string? text, bool ok, string? formatted)
    {
        Assert.Equal(ok, ScheduleCalendar.TryParseTime(text, out var time));
        if (ok)
            Assert.Equal(formatted, ScheduleCalendar.FormatTime(time));
    }
}
