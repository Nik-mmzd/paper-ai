using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Pipeline;

/// <summary>Several editions over shared sources: what each of them takes, pays for and keeps.</summary>
public class EditionTests
{
    private static readonly DateTimeOffset Now = Make.Now;

    private static EditionService Service(PipelineHarness h) =>
        new(h.Settings, new EditionRepository(h.Db), h.Service, NullLogger<EditionService>.Instance);

    private static Task<RunOutcome> RunAsync(PipelineHarness h, string editionId) =>
        h.RunAsync(new RunOptions(RunTrigger.Cli) { EditionId = editionId });

    [Fact]
    public async Task A_shared_source_feeds_both_editions_and_each_numbers_its_issues()
    {
        using var h = new PipelineHarness();
        var evening = await Service(h).CreateAsync("Вечерняя", "ru", CancellationToken.None);
        await h.AddSourceAsync([Edition.MainId, evening.Id], "https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Новость [rubric=Политика]", title: "Новость"));

        var main = await RunAsync(h, Edition.MainId);
        var second = await RunAsync(h, evening.Id);
        h.Plugin.Items["https://a.example/rss"].Add(Make.News("a2", Now.AddMinutes(-10), "Ещё [rubric=Политика]", title: "Ещё"));
        var mainAgain = await RunAsync(h, Edition.MainId);

        // The second edition takes the post the first one already published.
        Assert.Equal((RunStatus.Succeeded, RunStatus.Succeeded, RunStatus.Succeeded), (main.Status, second.Status, mainAgain.Status));
        Assert.Equal((1L, 1L, 2L), (main.Issue!.Number!.Value, second.Issue!.Number!.Value, mainAgain.Issue!.Number!.Value));
        Assert.Equal("Ещё", mainAgain.Issue.Lead!.Title);
        Assert.Equal((Edition.MainId, evening.Id, evening.Name), (main.EditionId, second.EditionId, second.EditionName));
        Assert.Equal([Edition.MainId, evening.Id, Edition.MainId], h.Output.Editions);

        var mainIssues = await h.Issues.ListAsync(Edition.MainId, 10, CancellationToken.None);
        Assert.Equal([2L, 1L], mainIssues.Select(i => i.Number));
        Assert.Equal(evening.Id, Assert.Single(await h.Issues.ListAsync(evening.Id, 10, CancellationToken.None)).EditionId);
        Assert.Equal(3, (await h.Issues.ListAsync(null, 10, CancellationToken.None)).Count);
        Assert.Equal(evening.Id, (await h.Runs.ListAsync(evening.Id, 1, CancellationToken.None)).Single().EditionId);
        Assert.Equal(1L, (await h.Runs.ListAsync(evening.Id, 1, CancellationToken.None)).Single().IssueNumber);
    }

    [Fact]
    public async Task An_edition_reads_only_its_sources()
    {
        using var h = new PipelineHarness();
        var tech = await Service(h).CreateAsync("Tech", "en", CancellationToken.None);
        await h.AddSourceAsync([Edition.MainId], "https://news.example/rss", "News",
            Make.News("n1", Now.AddHours(-1), "Выборы [rubric=Политика]", title: "Выборы"));
        await h.AddSourceAsync([tech.Id], "https://tech.example/rss", "Tech",
            Make.News("t1", Now.AddHours(-1), "Linux 7.0 [rubric=Technology]", title: "Linux"));

        var outcome = await RunAsync(h, tech.Id);

        Assert.Equal("Linux", outcome.Issue!.Lead!.Title);
        Assert.Equal(1, outcome.Counters.Sources);
        Assert.Equal("en", outcome.Issue.Language);
        Assert.Single(h.Plugin.Requests);
    }

    [Fact]
    public async Task A_copy_reuses_the_answers_of_the_model_and_other_instructions_pay_again()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Новость [rubric=Политика]", title: "Новость"),
            Make.News("a2", Now.AddHours(-2), "Котики [skip]", title: "Котики"));
        await RunAsync(h, Edition.MainId);
        var copy = await Service(h).CopyAsync(Edition.MainId, "Копия", CancellationToken.None);
        var analyses = h.Llm.Requests.Count(r => r.SchemaName == "post_analysis");

        var second = await RunAsync(h, copy.Id);

        Assert.Equal(RunStatus.Succeeded, second.Status);
        Assert.Equal(analyses, h.Llm.Requests.Count(r => r.SchemaName == "post_analysis"));
        Assert.Equal(2, second.Counters.AnalysisCached);

        // The copy's "Filtered" list knows its own verdicts.
        var filtered = await h.Items.ListFilteredAsync(copy.Id, Now.AddDays(-1), 10, CancellationToken.None);
        Assert.Equal(["Котики"], filtered.Select(f => f.Title));

        h.ChangeSettings(s => s.FindEdition(copy.Id)!.Content.EditorialInstructions = "Только о политике.");
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.RunAsync(new RunOptions(RunTrigger.Cli, RunMode.Period, Now.AddHours(-3), Now.AddMinutes(1)) { EditionId = copy.Id });
        Assert.Equal(analyses + 2, h.Llm.Requests.Count(r => r.SchemaName == "post_analysis"));
    }

    [Fact]
    public async Task Repeats_of_published_news_are_looked_for_in_the_same_edition_only()
    {
        using var h = new PipelineHarness();
        var other = await Service(h).CreateAsync("Другая", "ru", CancellationToken.None);
        await h.AddSourceAsync([Edition.MainId, other.Id], "https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Новость [rubric=Политика]", title: "Новость"));
        await RunAsync(h, Edition.MainId);
        var requestsBefore = h.Llm.Requests.Count;

        await RunAsync(h, other.Id);
        var otherComposition = h.Llm.Requests.Skip(requestsBefore).Single(r => r.SchemaName != "post_analysis");
        h.Plugin.Items["https://a.example/rss"].Add(Make.News("a2", Now.AddMinutes(-5), "Ещё [rubric=Политика]", title: "Ещё"));
        requestsBefore = h.Llm.Requests.Count;
        await RunAsync(h, Edition.MainId);
        var mainComposition = h.Llm.Requests.Skip(requestsBefore).Single(r => r.SchemaName != "post_analysis");

        Assert.DoesNotContain("Already published", otherComposition.User);
        Assert.Contains("Already published", mainComposition.User);
    }

    [Fact]
    public async Task Deleting_an_edition_deletes_its_issues_but_not_the_sources_and_the_other_editions()
    {
        using var h = new PipelineHarness();
        var service = Service(h);
        var other = await service.CreateAsync("Другая", "ru", CancellationToken.None);
        var sourceId = await h.AddSourceAsync([Edition.MainId, other.Id], "https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Новость [rubric=Политика]", title: "Новость"));
        await RunAsync(h, Edition.MainId);
        var otherRun = await RunAsync(h, other.Id);

        await service.DeleteAsync(other.Id, CancellationToken.None);

        Assert.Null(h.Settings.Get().FindEdition(other.Id));
        Assert.Empty(await h.Issues.ListAsync(other.Id, 10, CancellationToken.None));
        Assert.Single(await h.Issues.ListAsync(Edition.MainId, 10, CancellationToken.None));
        Assert.Null(await h.Issues.GetDataAsync(otherRun.IssueId!.Value, CancellationToken.None));
        Assert.Equal([Edition.MainId], (await h.Sources.GetAsync(sourceId, CancellationToken.None))!.Editions);
        await using var c = await h.Db.OpenAsync(CancellationToken.None);
        Assert.Equal(0, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM item_analyses WHERE edition_id = @id", new { id = other.Id }));
        Assert.True(await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM item_analyses WHERE edition_id = 'main'") > 0);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteAsync(Edition.MainId, CancellationToken.None));
    }

    [Fact]
    public async Task A_copy_reads_the_same_sources_with_its_schedule_off()
    {
        using var h = new PipelineHarness();
        h.ChangeSettings(s =>
        {
            s.Editions[0].Schedule.Enabled = true;
            s.Editions[0].Schedule.Rules = [new ScheduleRule { Time = "07:00" }];
        });
        var sourceId = await h.AddSourceAsync("https://a.example/rss", "A");

        var copy = await Service(h).CopyAsync(Edition.MainId, h.Main.Name, CancellationToken.None);

        Assert.Equal(h.Main.Name + " (2)", copy.Name);
        Assert.False(copy.Schedule.Enabled);
        Assert.Single(copy.Schedule.Rules);
        Assert.Equal(new[] { Edition.MainId, copy.Id }.Order(StringComparer.Ordinal), (await h.Sources.GetAsync(sourceId, CancellationToken.None))!.Editions);
        Assert.False(Service(h).IsNameFree(" " + h.Main.Name.ToUpperInvariant()));
        Assert.True(Service(h).IsNameFree(h.Main.Name, Edition.MainId));
    }

    [Fact]
    public async Task An_unknown_edition_does_not_start_a_run()
    {
        using var h = new PipelineHarness();

        var e = await Assert.ThrowsAsync<KeyNotFoundException>(() => RunAsync(h, "nope"));

        Assert.Contains("nope", e.Message);
        Assert.Empty(await h.Runs.ListAsync(null, 10, CancellationToken.None));
    }

    [Fact]
    public async Task The_command_line_runs_the_named_edition_or_all_of_them()
    {
        using var h = new PipelineHarness();
        var other = await Service(h).CreateAsync("Вечерняя", "ru", CancellationToken.None);
        await h.AddSourceAsync([Edition.MainId], "https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));
        var settings = h.Settings.Get();

        Assert.Equal([Edition.MainId, other.Id], CommandLineRun.Select(settings, null).Select(e => e.Id));
        Assert.Equal([other.Id], CommandLineRun.Select(settings, "вечерняя").Select(e => e.Id));
        Assert.Throws<KeyNotFoundException>(() => CommandLineRun.Select(settings, "Утренняя"));

        var started = new List<string>();
        var outcomes = await CommandLineRun.RunAsync(h.Service, CommandLineRun.Select(settings, null), e => started.Add(e.Id), null, CancellationToken.None);

        Assert.Equal([Edition.MainId, other.Id], started);
        Assert.Equal([RunStatus.Succeeded, RunStatus.Empty], outcomes.Select(o => o.Status));
        Assert.Equal(CommandLineResult.Ok, CommandLineRun.Worst(outcomes, 2));
        Assert.Equal(CommandLineResult.RunFailed, CommandLineRun.Worst(outcomes, 3));
        var failed = outcomes[1] with { Status = RunStatus.Failed };
        Assert.Equal(CommandLineResult.RunFailed, CommandLineRun.Worst([outcomes[0], failed], 2));
        var outputFailed = outcomes[0] with { Outputs = [new PaperAi.Core.Output.OutputResult("pdf", null, "disk full")] };
        Assert.Equal(CommandLineResult.OutputFailed, CommandLineRun.Worst([outputFailed, outcomes[1]], 2));
    }
}
