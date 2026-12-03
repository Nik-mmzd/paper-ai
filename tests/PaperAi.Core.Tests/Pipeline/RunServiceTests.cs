using Dapper;
using PaperAi.Core.Llm;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Pipeline;

public class RunServiceTests
{
    private static readonly DateTimeOffset Now = Make.Now;

    [Fact]
    public async Task Full_run_filters_summarizes_and_publishes()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "Лента A",
            Make.News("a1", Now.AddHours(-1), "Выпущено ядро Linux 7.0 [rubric=Технологии] [imp=5]", title: "Linux 7.0", url: "https://a.example/linux"),
            Make.News("a2", Now.AddHours(-2), "Скидки! erid: 2VtzqvWgxEH", title: "Скидки"),
            Make.News("a3", Now.AddHours(-3), "Купите курс [ad]", title: "Курс"));
        await h.AddSourceAsync("https://b.example/rss", "Лента B",
            Make.News("b1", Now.AddHours(-1), "Выборы в парламент [rubric=Политика] [imp=3]", title: "Выборы"),
            Make.News("b2", Now.AddMinutes(-30), "Linux 7.0 вышел, подробнее [rubric=Технологии] [imp=4]", title: "Linux тоже", url: "https://b.example/2",
                links: ["https://a.example/linux"]));

        var outcome = await h.RunAsync();

        Assert.Equal(RunStatus.Succeeded, outcome.Status);
        var issue = outcome.Issue!;
        Assert.Equal("Linux 7.0", issue.Lead!.Title);
        Assert.Equal(2, issue.Lead.Sources.Count);
        var section = Assert.Single(issue.Sections);
        Assert.Equal("Политика", section.Rubric);
        Assert.Equal("Выборы", Assert.Single(section.Notes).Title);
        Assert.Equal(1, issue.Stats.FilteredByRules);
        Assert.Equal(1, issue.Stats.AdsByModel);
        Assert.Equal(1, issue.Stats.Duplicates);
        Assert.Equal(2, issue.Stats.Notes);
        Assert.Single(h.Output.Written);

        var roles = (await h.Issues.GetItemsAsync(outcome.IssueId!.Value, CancellationToken.None)).Select(r => r.Role).Order().ToList();
        Assert.Equal(["ad_model", "ad_rule", "duplicate", "note", "note"], roles);
    }

    [Fact]
    public async Task Next_run_does_not_repeat_published_posts_and_reuses_nothing_from_the_model()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость [imp=3]", title: "Новость"));
        await h.RunAsync();
        var calls = h.Llm.Requests.Count;

        h.Time.Advance(TimeSpan.FromHours(1));
        var second = await h.RunAsync();

        Assert.Equal(RunStatus.Empty, second.Status);
        Assert.Equal(0, second.Counters.Candidates);
        Assert.Equal(calls, h.Llm.Requests.Count);
    }

    [Fact]
    public async Task Posts_older_than_the_lookback_are_ignored()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("old", Now.AddHours(-30), "Старая новость", title: "Старая"),
            Make.News("new", Now.AddHours(-2), "Свежая новость", title: "Свежая"));

        var outcome = await h.RunAsync();

        Assert.Equal(1, outcome.Counters.Candidates);
        Assert.Equal(Now.AddHours(-24), Assert.Single(h.Plugin.Requests).NotBefore);
    }

    [Fact]
    public async Task Post_the_model_failed_on_stays_queued_for_the_next_run()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("ok", Now.AddHours(-1), "Хорошая новость", title: "Хорошая"),
            Make.News("bad", Now.AddHours(-2), "Сломанная [fail]", title: "Сломанная"));

        var first = await h.RunAsync();
        Assert.Equal(1, first.Counters.Failed);
        Assert.Equal(1, first.Issue!.Stats.Failed);

        // The provider recovers; the post was not consumed, so it comes back.
        h.Plugin.Items["https://a.example/rss"][1] = Make.News("bad", Now.AddHours(-2), "Починенная", title: "Починенная");
        h.Time.Advance(TimeSpan.FromMinutes(10));
        var second = await h.RunAsync();

        Assert.Equal(RunStatus.Succeeded, second.Status);
        Assert.Equal("Починенная", second.Issue!.Lead!.Title);
    }

    [Fact]
    public async Task Broken_source_does_not_stop_the_run_and_keeps_its_cursor()
    {
        using var h = new PipelineHarness();
        var good = await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));
        var bad = await h.AddSourceAsync("https://broken.example/rss", "B");
        await using (var c = await h.Db.OpenAsync(CancellationToken.None))
            await c.ExecuteAsync("UPDATE sources SET cursor = 'keep-me' WHERE id = @bad", new { bad });
        h.Plugin.Broken.Add("https://broken.example/rss");

        var outcome = await h.RunAsync();

        Assert.Equal(RunStatus.Succeeded, outcome.Status);
        Assert.Equal(1, outcome.Counters.FailedSources);
        var badSource = await h.Sources.GetAsync(bad, CancellationToken.None);
        Assert.Equal("keep-me", badSource!.Cursor);
        Assert.Equal("error", badSource.LastStatus);
        Assert.NotNull((await h.Sources.GetAsync(good, CancellationToken.None))!.Cursor);
    }

    [Fact]
    public async Task Period_mode_takes_published_posts_again_and_does_not_move_cursors()
    {
        using var h = new PipelineHarness();
        var id = await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));
        await h.RunAsync();
        var cursor = (await h.Sources.GetAsync(id, CancellationToken.None))!.Cursor;
        h.Time.Advance(TimeSpan.FromHours(1));
        h.Plugin.Items["https://a.example/rss"].Add(Make.News("a2", Now.AddMinutes(30), "Ещё новость", title: "Ещё"));

        var outcome = await h.RunAsync(new RunOptions(RunTrigger.Cli, RunMode.Period, Now.AddHours(-3), Now.AddHours(2)));

        Assert.Equal(RunStatus.Succeeded, outcome.Status);
        Assert.Equal(2, outcome.Counters.Candidates);
        Assert.Equal(cursor, (await h.Sources.GetAsync(id, CancellationToken.None))!.Cursor);
        Assert.DoesNotContain(h.Llm.Requests, r => r.User.Contains("Already published", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_period_in_the_past_tells_the_sources_its_end_and_leaves_later_posts_out()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("old", Now.AddDays(-5), "Старая [imp=3]", title: "Старая"),
            Make.News("in", Now.AddDays(-3), "В периоде [imp=3]", title: "В периоде"),
            Make.News("new", Now.AddHours(-1), "Сегодняшняя [imp=3]", title: "Сегодняшняя"));

        var outcome = await h.RunAsync(new RunOptions(RunTrigger.Cli, RunMode.Period, Now.AddDays(-4), Now.AddDays(-2)));

        var request = Assert.Single(h.Plugin.Requests);
        Assert.Equal(Now.AddDays(-2), request.NotAfter);
        Assert.Null(request.Cursor);
        Assert.Equal(RunLimits.PeriodFetchLimit, request.MaxItems);
        Assert.Equal(1, outcome.Counters.Candidates);
        Assert.Equal("В периоде", outcome.Issue!.Lead!.Title);
    }

    [Fact]
    public async Task A_run_since_the_last_one_has_no_end_and_asks_for_the_read_limit()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));

        await h.RunAsync();

        var request = Assert.Single(h.Plugin.Requests);
        Assert.Null(request.NotAfter);
        Assert.Equal(h.Settings.Get().Collection.MaxItemsPerSource, request.MaxItems);
    }

    [Fact]
    public async Task Recent_headlines_are_passed_to_composition()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Первая", title: "Первая новость"));
        await h.RunAsync();
        h.Plugin.Items["https://a.example/rss"].Add(Make.News("a2", Now.AddMinutes(30), "Вторая", title: "Вторая новость"));
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.RunAsync();

        var last = h.Llm.Requests.Last(r => r.SchemaName == "rubric_notes");
        Assert.Contains("Already published:\n- Первая новость", last.User.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task Limits_keep_the_freshest_and_leave_the_rest_queued()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("1", Now.AddHours(-1), "Первая", title: "Первая"),
            Make.News("2", Now.AddHours(-2), "Вторая", title: "Вторая"),
            Make.News("3", Now.AddHours(-3), "Третья", title: "Третья"));

        var first = await h.RunAsync(new RunOptions(RunTrigger.Cli) { MaxItemsPerRun = 2 });
        Assert.Equal(1, first.Counters.SkippedByLimits);
        Assert.Equal(1, first.Issue!.Stats.SkippedByLimits);
        Assert.DoesNotContain(AllTitles(first), t => t == "Третья");

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var second = await h.RunAsync(new RunOptions(RunTrigger.Cli) { MaxItemsPerRun = 2 });
        Assert.Equal(["Третья"], AllTitles(second));
    }

    [Fact]
    public async Task Rate_limit_stops_the_model_step_and_keeps_posts_queued()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A",
            Enumerable.Range(1, 10).Select(i => Make.News($"n{i}", Now.AddMinutes(-i), $"Новость {i}", title: $"Новость {i}")).ToArray());
        h.Llm.Fail = _ => new LlmRateLimitException("HTTP 429", TimeSpan.FromHours(1));

        var outcome = await h.RunAsync(new RunOptions(RunTrigger.Cli) { MaxParallelRequests = 1 });

        Assert.Equal(RunStatus.Failed, outcome.Status);
        Assert.Contains("429", outcome.Error);
        Assert.Null(outcome.IssueId);
        Assert.Equal(10, outcome.Counters.Failed);
        await using var c = await h.Db.OpenAsync(CancellationToken.None);
        Assert.Equal(0, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM issue_items"));
    }

    [Fact]
    public async Task Full_text_is_downloaded_for_previews_and_used_for_analysis()
    {
        using var h = new PipelineHarness();
        h.FullText.Pages["https://a.example/art"] = "Полный текст статьи с подробностями.";
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("a1", Now.AddHours(-1), "Превью", title: "Статья", url: "https://a.example/art", needsFullText: true),
            Make.News("a2", Now.AddHours(-1), "Пост", title: "Пост", url: "https://a.example/offline", needsFullText: true));

        var outcome = await h.RunAsync();

        Assert.Equal(1, outcome.Counters.FullTextFetched);
        Assert.Equal(1, outcome.Counters.FullTextFailed);
        Assert.Contains(h.Llm.Requests, r => r.User.Contains("Полный текст статьи", StringComparison.Ordinal));

        // A network failure is retried next time; a successful download is not repeated.
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.RunAsync(new RunOptions(RunTrigger.Cli, RunMode.Period, Now.AddHours(-3), Now.AddHours(1)));
        Assert.Equal(1, h.FullText.Requests.Count(u => u == "https://a.example/art"));
        Assert.Equal(2, h.FullText.Requests.Count(u => u == "https://a.example/offline"));
    }

    [Fact]
    public async Task Old_posts_are_purged_but_issues_stay()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));
        var first = await h.RunAsync();

        h.Time.Advance(TimeSpan.FromDays(31));
        var later = await h.RunAsync();

        Assert.Equal(1, later.Counters.Purged);
        Assert.Equal(0, await h.Items.CountAsync(CancellationToken.None));
        Assert.NotNull(await h.Issues.GetDataAsync(first.IssueId!.Value, CancellationToken.None));
    }

    [Fact]
    public async Task Only_one_run_at_a_time()
    {
        using var h = new PipelineHarness();
        await h.AddSourceAsync("https://a.example/rss", "A", Make.News("a1", Now.AddHours(-1), "Новость", title: "Новость"));
        var gate = new TaskCompletionSource();
        h.Llm.Fail = _ =>
        {
            gate.Task.Wait(TestContext.Current.CancellationToken);
            return null;
        };

        var first = Task.Run(() => h.RunAsync(), TestContext.Current.CancellationToken);
        while (!h.Service.IsRunning)
            await Task.Delay(10, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.RunAsync());
        gate.SetResult();
        Assert.Equal(RunStatus.Succeeded, (await first).Status);
    }

    [Fact]
    public async Task Rubric_names_are_shown_in_the_issue_language_when_the_model_gives_them()
    {
        using var h = new PipelineHarness();
        h.RubricTitle = rubric => rubric == "Политика" ? "Політика" : null;
        await h.AddSourceAsync("https://a.example/rss", "A",
            Make.News("1", Now.AddHours(-1), "Главное [rubric=Политика] [imp=5]", title: "Главное"),
            Make.News("2", Now.AddHours(-2), "Ещё [rubric=Политика] [imp=2]", title: "Ещё"),
            Make.News("3", Now.AddHours(-3), "Наука [rubric=Наука] [imp=2]", title: "Наука"));

        var issue = (await h.RunAsync()).Issue!;

        Assert.Equal("Політика", issue.Lead!.Rubric);
        Assert.Equal(["Політика", "Наука"], issue.Sections.Select(s => s.Rubric));
    }

    [Theory]
    [InlineData("  «Політика» ", "Політика")]
    [InlineData("", null)]
    [InlineData("line one\nline two", null)]
    public void Rubric_title_must_be_one_short_line(string value, string? expected) =>
        Assert.Equal(expected, RubricComposer.CleanTitle(value));

    private static List<string> AllTitles(RunOutcome o) =>
        o.Issue!.Sections.SelectMany(s => s.Notes).Select(n => n.Title).Prepend(o.Issue.Lead!.Title).ToList();
}
