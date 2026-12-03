using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Pipeline;

public class PeriodLimitsTests
{
    private static readonly DateTimeOffset Now = Make.Now;

    [Theory]
    [InlineData(1, 1, 1.0)]
    [InlineData(24, 1, 1.0)]
    [InlineData(48, 2, 1.0)]
    [InlineData(72, 3, 1.5)]
    [InlineData(7 * 24, 7, 3.5)]
    [InlineData(7 * 24 + 1, 8, 4.0)]
    public void Days_are_counted_up_and_the_default_multiplier_is_half_of_them(int hours, int days, double multiplier)
    {
        Assert.Equal(days, new PeriodDays(Now.AddHours(-hours), Now).Count);
        Assert.Equal(multiplier, PeriodDays.DefaultMultiplier(Now.AddHours(-hours), Now));
    }

    [Fact]
    public void Days_are_counted_back_from_the_end_of_the_period()
    {
        var days = new PeriodDays(Now.AddHours(-60), Now);

        Assert.Equal(3, days.Count);
        Assert.Equal(0, days.IndexOf(Now));
        Assert.Equal(0, days.IndexOf(Now.AddHours(-23)));
        Assert.Equal(1, days.IndexOf(Now.AddHours(-24)));
        Assert.Equal(2, days.IndexOf(Now.AddHours(-60)));
        Assert.Equal(2, days.IndexOf(Now.AddHours(-100)));
    }

    [Fact]
    public void Scale_rounds_up_and_keeps_no_limit()
    {
        Assert.Equal(70, PeriodDays.Scale(20, 3.5));
        Assert.Equal(4, PeriodDays.Scale(3, 1.1));
        Assert.Equal(0, PeriodDays.Scale(0, 3.5));
        Assert.Equal(int.MaxValue, PeriodDays.Scale(int.MaxValue, 2));
    }

    [Fact]
    public void Spread_takes_the_days_in_turns_and_gives_a_quiet_day_s_share_to_the_others()
    {
        var days = new PeriodDays(Now.AddDays(-3), Now);
        var hours = new[] { 1, 2, 3, 4, 30, 50, 51 };

        var order = days.Spread(hours, h => Now.AddHours(-h), x => x.Order()).ToList();

        Assert.Equal([1, 30, 50, 2, 51, 3, 4], order);
    }

    [Fact]
    public void Since_the_last_run_the_settings_are_taken_as_they_are()
    {
        var c = new CollectionSettings { MaxItemsPerSource = 20, MaxItemsPerRun = 50, IssueMaxPerSource = 3, IssueMaxNews = 10 };

        var limits = RunLimits.For(new RunOptions(RunTrigger.Manual), c, Now.AddDays(-7), Now);

        Assert.Equal(new RunLimits(20, 20, 50, 3, 10, null, 1), limits);
    }

    [Fact]
    public void A_period_multiplies_the_limits_and_asks_the_sources_for_everything_when_shared_out_by_day()
    {
        var c = new CollectionSettings { MaxItemsPerSource = 20, MaxItemsPerRun = 50, IssueMaxPerSource = 3, IssueMaxNews = 0 };
        var week = new RunOptions(RunTrigger.Manual, RunMode.Period, Now.AddDays(-7), Now);

        var even = RunLimits.For(week, c, Now.AddDays(-7), Now);
        var important = RunLimits.For(week with { Selection = PeriodSelection.MostImportant, LimitMultiplier = 2 }, c, Now.AddDays(-7), Now);

        Assert.Equal((RunLimits.PeriodFetchLimit, 70, 175, 11, 0, 3.5), (even.FetchPerSource, even.ReadPerSource, even.ReadPerRun, even.IssuePerSource, even.IssueNews, even.Multiplier));
        Assert.Equal(7, even.Days!.Count);
        Assert.Equal((40, 40, 100, 6, 0, 2.0), (important.FetchPerSource, important.ReadPerSource, important.ReadPerRun, important.IssuePerSource, important.IssueNews, important.Multiplier));
        Assert.Null(important.Days);
    }

    [Fact]
    public void A_single_day_is_not_shared_out()
    {
        var c = new CollectionSettings { MaxItemsPerSource = 20, MaxItemsPerRun = 50 };
        var day = new RunOptions(RunTrigger.Manual, RunMode.Period, Now.AddDays(-1), Now);

        var limits = RunLimits.For(day, c, Now.AddDays(-1), Now);

        Assert.Null(limits.Days);
        Assert.Equal((20, 20, 50, 1.0), (limits.FetchPerSource, limits.ReadPerSource, limits.ReadPerRun, limits.Multiplier));
    }

    [Fact]
    public void Read_limits_share_out_a_period_by_day_or_take_the_freshest()
    {
        // A post every hour of the last three days.
        var window = Enumerable.Range(0, 72).Select(h => Make.Item(h + 1, "p", at: Now.AddHours(-h).AddMinutes(-1))).ToList();
        var days = new PeriodDays(Now.AddDays(-3), Now);

        var even = RunService.ApplyLimits(window, perSource: 6, perRun: 5, days);
        var freshest = RunService.ApplyLimits(window, perSource: 6, perRun: 5);

        Assert.Equal([1L, 2, 25, 26, 49], even.Select(i => i.Id));
        Assert.Equal([0, 0, 1, 1, 2], even.Select(i => days.IndexOf(i.PublishedAt)));
        Assert.Equal([1L, 2, 3, 4, 5], freshest.Select(i => i.Id));
    }

    [Fact]
    public void Issue_limits_take_the_most_important_news_of_every_day()
    {
        static AnalyzedStory S(long id, int importance, int hoursAgo) =>
            new(ThreadAssembler.Build([Make.Item(id, "t", at: Now.AddHours(-hoursAgo))], [], 0)[0],
                new Analysis(Verdicts.Keep, "Tech", "t" + id, "s", importance), "src");
        var stories = new[] { S(1, 5, 1), S(2, 4, 2), S(3, 4, 3), S(4, 1, 30), S(5, 2, 31) };
        var days = new PeriodDays(Now.AddDays(-2), Now);

        Assert.Equal([1L, 2, 5], ImportanceSelector.PerSource(stories, 3, days).Kept.Select(s => s.Story.Anchor.Id));
        Assert.Equal([1L, 2, 3], ImportanceSelector.PerSource(stories, 3).Kept.Select(s => s.Story.Anchor.Id));

        var groups = stories.Select(s => new DuplicateGroup(s, [])).ToList();
        Assert.Equal([1L, 5], ImportanceSelector.PerIssue(groups, 2, days).Kept.Select(g => g.Main.Story.Anchor.Id));
        Assert.Equal([1L, 2], ImportanceSelector.PerIssue(groups, 2).Kept.Select(g => g.Main.Story.Anchor.Id));
    }
}
