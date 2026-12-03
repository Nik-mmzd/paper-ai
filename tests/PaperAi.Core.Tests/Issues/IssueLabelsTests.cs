using PaperAi.Core.Issues;

namespace PaperAi.Core.Tests.Issues;

public class IssueLabelsTests
{
    private const string Nbsp = " ";

    private static DateTimeOffset Msk(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(3));

    [Fact]
    public void Russian_dates()
    {
        var labels = IssueLabels.For("ru", IssueTestKit.Msk);

        Assert.Equal("ru", labels.Language);
        Assert.Equal("3 декабря 2026", labels.FormatDate(Msk(2026, 12, 3, 9)));
        Assert.Equal("Четверг, 3 декабря 2026", labels.FormatLongDate(Msk(2026, 12, 3, 9)));
        Assert.Equal("09:05", labels.FormatTime(Msk(2026, 12, 3, 9, 5)));
        Assert.Equal($"Выпуск №{Nbsp}42", labels.FormatIssueNumber(42));
    }

    [Fact]
    public void Russian_periods()
    {
        var labels = IssueLabels.For("ru", IssueTestKit.Msk);

        Assert.Equal("3 декабря 2026, 06:00–12:00", labels.FormatPeriod(Msk(2026, 12, 3, 6), Msk(2026, 12, 3, 12)));
        Assert.Equal("2 декабря, 09:00 — 3 декабря 2026, 09:00", labels.FormatPeriod(Msk(2026, 12, 2, 9), Msk(2026, 12, 3, 9)));
        Assert.Equal("31 декабря 2025, 22:00 — 1 января 2026, 06:00", labels.FormatPeriod(Msk(2025, 12, 31, 22), Msk(2026, 1, 1, 6)));
    }

    [Fact]
    public void English_dates_and_periods()
    {
        var labels = IssueLabels.For("en", IssueTestKit.Msk);

        Assert.Equal("December 3, 2026", labels.FormatDate(Msk(2026, 12, 3, 9)));
        Assert.Equal("Thursday, December 3, 2026", labels.FormatLongDate(Msk(2026, 12, 3, 9)));
        Assert.Equal($"9:05{Nbsp}AM", labels.FormatTime(Msk(2026, 12, 3, 9, 5)));
        Assert.Equal($"Issue No.{Nbsp}7", labels.FormatIssueNumber(7));
        Assert.Equal(
            $"December 2, 9:00{Nbsp}AM – December 3, 2026, 9:00{Nbsp}AM",
            labels.FormatPeriod(Msk(2026, 12, 2, 9), Msk(2026, 12, 3, 9)));
        Assert.Equal(
            $"December 3, 2026, 3:00{Nbsp}AM–9:00{Nbsp}AM",
            labels.FormatPeriod(Msk(2026, 12, 3, 3), Msk(2026, 12, 3, 9)));
    }

    [Fact]
    public void Times_are_shown_in_the_local_time_zone()
    {
        var labels = IssueLabels.For("ru", IssueTestKit.Msk);
        var utc = new DateTimeOffset(2026, 12, 2, 23, 30, 0, TimeSpan.Zero);

        Assert.Equal("02:30", labels.FormatTime(utc));
        Assert.Equal("3 декабря 2026", labels.FormatDate(utc));
    }

    [Fact]
    public void Source_time_shows_the_date_only_for_other_days()
    {
        var labels = IssueLabels.For("ru", IssueTestKit.Msk);
        var reference = Msk(2026, 12, 3, 9);

        Assert.Equal("07:12", labels.FormatSourceTime(Msk(2026, 12, 3, 7, 12), reference));
        Assert.Equal($"2{Nbsp}дек., 18:40", labels.FormatSourceTime(Msk(2026, 12, 2, 18, 40), reference));
        Assert.Equal($"31{Nbsp}дек.{Nbsp}2025, 23:00", labels.FormatSourceTime(Msk(2025, 12, 31, 23), Msk(2026, 1, 1, 9)));

        var en = IssueLabels.For("en", IssueTestKit.Msk);
        Assert.Equal($"Dec{Nbsp}2, 6:40{Nbsp}PM", en.FormatSourceTime(Msk(2026, 12, 2, 18, 40), reference));
    }

    [Theory]
    [InlineData("ru", "ru", "Главное")]
    [InlineData("RU-ru", "ru", "Главное")]
    [InlineData("en", "en", "Top story")]
    [InlineData("de", "en", "Top story")]
    [InlineData("", "en", "Top story")]
    [InlineData(null, "en", "Top story")]
    public void Unknown_languages_fall_back_to_english(string? language, string expected, string lead)
    {
        var labels = IssueLabels.For(language, IssueTestKit.Msk);

        Assert.Equal(expected, labels.Language);
        Assert.Equal(lead, labels.Lead);
    }
}
