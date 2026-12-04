using PaperAi.Core.Pipeline;
using PaperAi.Core.Rules;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Core.Tests.Pipeline;

namespace PaperAi.Core.Tests.Filters;

public class FilteredItemsTests
{
    private static readonly DateTimeOffset Now = Make.Now;

    [Fact]
    public async Task Lists_ads_skips_and_repeats_with_reasons()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "Лента A",
            Make.News("a1", Now.AddHours(-1), "Выпущено ядро Linux 7.0 [rubric=Технологии] [imp=5]", title: "Linux 7.0", url: "https://a.example/linux"),
            Make.News("a2", Now.AddHours(-2), "Скидки! erid: 2VtzqvWgxEH", title: "Скидки"),
            Make.News("a3", Now.AddHours(-3), "Купите курс [ad]", title: "Курс"),
            Make.News("a4", Now.AddHours(-4), "Котики [skip]", title: "Котики"));
        await h.AddSourceAsync("https://b.example/rss", "Лента B",
            Make.News("b1", Now.AddHours(-1), "Выборы в парламент [rubric=Политика] [imp=3]", title: "Выборы"),
            Make.News("b2", Now.AddMinutes(-30), "Linux 7.0 вышел [rubric=Технологии] [imp=4]", title: "Linux тоже", url: "https://b.example/2",
                links: ["https://a.example/linux"]));
        var outcome = await h.RunAsync();
        Assert.Equal(RunStatus.Succeeded, outcome.Status);

        var filtered = await h.Items.ListFilteredAsync(Edition.MainId, Now.AddDays(-7), 100, CancellationToken.None);

        Assert.Equal(["Linux тоже", "Скидки", "Курс", "Котики"], filtered.Select(f => f.Title));
        Assert.Equal(
            [FilterOutcome.Duplicate, FilterOutcome.AdByRule, FilterOutcome.AdByModel, FilterOutcome.SkippedByModel],
            filtered.Select(f => f.Outcome));
        var ad = filtered[1];
        Assert.Equal("Лента A", ad.SourceName);
        Assert.Equal(new RuleReason(RuleReasonKind.EridInText, "2VtzqvWgxEH"), RuleReason.Parse(ad.RuleReason!));
        Assert.All(filtered.Where(f => f.Outcome != FilterOutcome.AdByRule), f => Assert.Null(f.RuleReason));
    }

    [Fact]
    public async Task Lists_what_an_issue_left_out_by_its_roles()
    {
        using var h = new PipelineHarness();
        h.ChangeSettings(s => s.Editions[0].Collection.IssueMaxNews = 2);
        await h.AddSourceAsync("https://a.example/rss", "Лента A",
            Make.News("a1", Now.AddHours(-1), "Выпущено ядро Linux 7.0 [rubric=Технологии] [imp=5]", title: "Linux 7.0", url: "https://a.example/linux"),
            Make.News("a2", Now.AddHours(-2), "Скидки! erid: 2VtzqvWgxEH", title: "Скидки"),
            Make.News("a3", Now.AddHours(-3), "Купите курс [ad]", title: "Курс"),
            Make.News("a4", Now.AddHours(-4), "Котики [skip]", title: "Котики"),
            Make.News("a5", Now.AddHours(-5), "Мелкая новость [rubric=Технологии] [imp=1]", title: "Мелочь"));
        await h.AddSourceAsync("https://b.example/rss", "Лента B",
            Make.News("b1", Now.AddHours(-1), "Выборы в парламент [rubric=Политика] [imp=3]", title: "Выборы"),
            Make.News("b2", Now.AddMinutes(-30), "Linux 7.0 вышел [rubric=Технологии] [imp=4]", title: "Linux тоже", url: "https://b.example/2",
                links: ["https://a.example/linux"]));
        var outcome = await h.RunAsync();
        Assert.Equal(RunStatus.Succeeded, outcome.Status);

        var left = await h.Items.ListLeftOutAsync(outcome.IssueId!.Value, 100, CancellationToken.None);

        Assert.Equal(["Linux тоже", "Скидки", "Курс", "Котики", "Мелочь"], left.Select(f => f.Title));
        Assert.Equal(
            [FilterOutcome.Duplicate, FilterOutcome.AdByRule, FilterOutcome.AdByModel, FilterOutcome.SkippedByModel, FilterOutcome.BelowTheCut],
            left.Select(f => f.Outcome));
        Assert.Equal(new RuleReason(RuleReasonKind.EridInText, "2VtzqvWgxEH"), RuleReason.Parse(left[1].RuleReason!));
        Assert.Equal(["Linux тоже"], (await h.Items.ListLeftOutAsync(outcome.IssueId.Value, 1, CancellationToken.None)).Select(f => f.Title));
        Assert.Empty(await h.Items.ListLeftOutAsync(outcome.IssueId.Value + 1, 100, CancellationToken.None));
    }

    [Theory]
    [InlineData("ad_rule", FilterOutcome.AdByRule)]
    [InlineData("ad_model", FilterOutcome.AdByModel)]
    [InlineData("skip", FilterOutcome.SkippedByModel)]
    [InlineData("duplicate", FilterOutcome.Duplicate)]
    [InlineData("dropped", FilterOutcome.AlreadyPublished)]
    [InlineData("cut", FilterOutcome.BelowTheCut)]
    [InlineData("note", null)]
    [InlineData("context", null)]
    [InlineData(null, null)]
    public void Maps_issue_roles(string? role, FilterOutcome? expected) => Assert.Equal(expected, FilteredItem.FromRole(role));

    [Fact]
    public async Task A_run_without_an_issue_still_shows_what_it_filtered()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Только реклама #реклама", title: "Реклама"));

        var outcome = await h.RunAsync();

        Assert.Equal(RunStatus.Empty, outcome.Status);
        var item = Assert.Single(await h.Items.ListFilteredAsync(Edition.MainId, Now.AddDays(-1), 100, CancellationToken.None));
        Assert.Equal(FilterOutcome.AdByRule, item.Outcome);
        Assert.Equal(new RuleReason(RuleReasonKind.Phrase, "#реклама"), RuleReason.Parse(item.RuleReason!));
    }

    [Fact]
    public async Task Respects_the_period_and_the_limit()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Первая #реклама", title: "1"),
            Make.News("a2", Now.AddHours(-2), "Вторая #реклама", title: "2"),
            Make.News("a3", Now.AddHours(-20), "Старая #реклама", title: "3"));
        await h.RunAsync();

        Assert.Equal(["1", "2"], (await h.Items.ListFilteredAsync(Edition.MainId, Now.AddHours(-10), 100, CancellationToken.None)).Select(f => f.Title));
        Assert.Equal(["1"], (await h.Items.ListFilteredAsync(Edition.MainId, Now.AddDays(-1), 1, CancellationToken.None)).Select(f => f.Title));
    }

    [Theory]
    [InlineData("ad", "note", null, FilterOutcome.AdByRule)]
    [InlineData("pass", "dropped", "keep", FilterOutcome.AlreadyPublished)]
    [InlineData("pass", "duplicate", "keep", FilterOutcome.Duplicate)]
    [InlineData("pass", "note", "skip", null)]
    [InlineData("pass", null, "skip", FilterOutcome.SkippedByModel)]
    [InlineData("pass", null, "ad", FilterOutcome.AdByModel)]
    [InlineData("pass", null, "keep", null)]
    [InlineData(null, "ad_model", "ad", FilterOutcome.AdByModel)]
    public void Classifies_by_rule_then_role_then_model(string? rule, string? role, string? model, FilterOutcome? expected) =>
        Assert.Equal(expected, FilteredItem.Classify(rule, role, model));
}
