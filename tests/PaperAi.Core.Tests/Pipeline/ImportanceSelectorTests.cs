using PaperAi.Core.Settings;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Pipeline;

public class ImportanceSelectorTests
{
    private static readonly DateTimeOffset Now = Make.Now;

    private static AnalyzedStory S(long id, int importance, long sourceId = 1, int minutesAgo = 0) =>
        new(ThreadAssembler.Build([Make.Item(id, "text " + id, sourceId: sourceId, at: Now.AddMinutes(-minutesAgo))], [], 0)[0],
            new Analysis(Verdicts.Keep, "Tech", "t" + id, "s", importance), "src" + sourceId);

    [Fact]
    public void Keeps_the_most_important_stories_of_each_source_then_the_freshest()
    {
        var stories = new[]
        {
            S(1, 2, sourceId: 1), S(2, 5, sourceId: 1), S(3, 4, sourceId: 1, minutesAgo: 10), S(4, 4, sourceId: 1, minutesAgo: 5),
            S(5, 1, sourceId: 2),
        };

        var (kept, cut) = ImportanceSelector.PerSource(stories, 2);

        Assert.Equal([2L, 4, 5], kept.Select(s => s.Story.Anchor.Id));
        Assert.Equal([1L, 3], cut.Select(s => s.Story.Anchor.Id));
    }

    [Fact]
    public void Zero_means_no_limit()
    {
        var stories = new[] { S(1, 1), S(2, 2), S(3, 3) };

        Assert.Equal(3, ImportanceSelector.PerSource(stories, 0).Kept.Count);
        var groups = stories.Select(s => new DuplicateGroup(s, [])).ToList();
        Assert.Equal(3, ImportanceSelector.PerIssue(groups, 0).Kept.Count);
    }

    [Fact]
    public void A_group_of_repeats_counts_once_with_the_importance_of_its_main_story()
    {
        var withRepeats = new DuplicateGroup(S(1, 4, sourceId: 1), [S(2, 2, sourceId: 2), S(3, 2, sourceId: 3)]);
        var single = new DuplicateGroup(S(4, 3), []);
        var minor = new DuplicateGroup(S(5, 1), []);

        var (kept, cut) = ImportanceSelector.PerIssue([minor, withRepeats, single], 2);

        Assert.Equal([withRepeats, single], kept);
        Assert.Equal([minor], cut);
    }

    [Fact]
    public async Task Run_puts_only_the_most_important_news_in_the_issue_and_does_not_carry_the_rest_over()
    {
        using var h = new PipelineHarness();
        h.ChangeSettings(s =>
        {
            s.Editions[0].Collection.IssueMaxPerSource = 2;
            s.Editions[0].Collection.IssueMaxNews = 2;
        });
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Главное [rubric=Политика] [imp=5]", title: "Главное"),
            Make.News("a2", Now.AddHours(-2), "Важное [rubric=Политика] [imp=4]", title: "Важное"),
            Make.News("a3", Now.AddHours(-3), "Мелочь [rubric=Политика] [imp=2]", title: "Мелочь"));
        await h.AddSourceAsync("https://b.example/rss", "B",
            Make.News("b1", Now.AddHours(-1), "Среднее [rubric=Наука] [imp=3]", title: "Среднее"));

        var first = await h.RunAsync();

        Assert.Equal(RunStatus.Succeeded, first.Status);
        var titles = first.Issue!.Sections.SelectMany(x => x.Notes).Prepend(first.Issue.Lead!).Select(n => n.Title).Order();
        Assert.Equal(["Важное", "Главное"], titles);
        Assert.Equal(2, first.Counters.CutByImportance);
        Assert.Equal(2, first.Issue.Stats.SkippedByLimits);
        var filtered = await h.Items.ListFilteredAsync(Edition.MainId, Now.AddDays(-1), 100, CancellationToken.None);
        Assert.Equal(["Среднее", "Мелочь"], filtered.Where(f => f.Outcome == FilterOutcome.BelowTheCut).Select(f => f.Title));

        h.Time.Advance(TimeSpan.FromHours(1));
        var second = await h.RunAsync();

        Assert.Equal(RunStatus.Empty, second.Status);
        Assert.Equal(0, second.Counters.Candidates);
    }
}
