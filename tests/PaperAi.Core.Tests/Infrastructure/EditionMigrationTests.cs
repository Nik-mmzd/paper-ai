using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Infrastructure;

/// <summary>A database of version 1.0 (schema 3) becomes the edition "main" of the settings migration.</summary>
public class EditionMigrationTests
{
    [Fact]
    public async Task Everything_stored_before_editions_belongs_to_the_edition_main()
    {
        using var temp = new TempDirectory();
        var db = new Database(temp.Combine("paperai.db"), NullLogger<Database>.Instance);
        var ct = TestContext.Current.CancellationToken;
        await CreateVersion3Async(db, ct);

        await using (var c = await db.OpenAsync(ct))
        {
            await c.ExecuteAsync(
                """
                INSERT INTO sources (id, plugin_id, name, created_at) VALUES (1, 'rss', 'A', 0), (2, 'rss', 'B', 0);
                INSERT INTO items (id, source_id, external_id, published_at, fetched_at, text, analysis_hash, analysis_verdict, analysis_json)
                VALUES (10, 1, 'x', 0, 0, 't', 'h1', 'keep', '{"verdict":"keep"}'),
                       (11, 2, 'y', 0, 0, 't', NULL, NULL, NULL);
                INSERT INTO runs (id, started_at, trigger, mode, status) VALUES (5, 0, 'manual', 'since_last', 'succeeded');
                INSERT INTO issues (id, run_id, created_at, period_from, period_to, mode, trigger, language, data_json)
                VALUES (3, 5, 0, 0, 0, 'since_last', 'manual', 'ru', '{}'), (7, 5, 0, 0, 0, 'since_last', 'manual', 'ru', '{}');
                INSERT INTO issue_items (issue_id, item_id, role) VALUES (7, 10, 'note');
                INSERT INTO app_state (key, value) VALUES ('schedule.checked_until', '1764750000000');
                """);
        }

        await db.MigrateAsync(ct);

        await using var after = await db.OpenAsync(ct);
        Assert.Equal([1L, 2L], await after.QueryAsync<long>("SELECT source_id FROM edition_sources WHERE edition_id = 'main' ORDER BY source_id"));
        Assert.Equal([(3L, 3L), (7L, 7L)], await after.QueryAsync<(long, long)>("SELECT id, number FROM issues WHERE edition_id = 'main' ORDER BY id"));
        Assert.Equal("main", await after.ExecuteScalarAsync<string>("SELECT edition_id FROM runs WHERE id = 5"));
        var analysis = Assert.Single(await after.QueryAsync<(long ItemId, string Edition, string Hash, string Verdict)>(
            "SELECT item_id, edition_id, hash, verdict FROM item_analyses"));
        Assert.Equal((10L, "main", "h1", "keep"), analysis);
        var columns = (await after.QueryAsync<string>("SELECT name FROM pragma_table_info('items')")).ToList();
        Assert.DoesNotContain("analysis_hash", columns);
        Assert.Equal("1764750000000", await after.ExecuteScalarAsync<string>("SELECT value FROM app_state WHERE key = 'schedule.checked_until.main'"));
        Assert.Equal(0L, await after.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM app_state WHERE key = 'schedule.checked_until'"));

        // The next issue of the edition continues the numbers.
        var issues = new IssueRepository(db);
        var (_, issue) = await issues.CreateAsync(5, "main", RunMode.SinceLastRun, RunTrigger.Manual, PaperAi.Core.Tests.Issues.IssueTestKit.LoadSample("ru"), [], ct);
        Assert.Equal(8L, issue.Number);
        var (_, first) = await issues.CreateAsync(5, "other", RunMode.SinceLastRun, RunTrigger.Manual, PaperAi.Core.Tests.Issues.IssueTestKit.LoadSample("ru"), [], ct);
        Assert.Equal(1L, first.Number);
    }

    /// <summary>Applies the migrations of version 1.0 only.</summary>
    private static async Task CreateVersion3Async(Database db, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        foreach (var (version, name) in Database.GetMigrations().Where(m => m.Version <= 3))
        {
            await using var stream = typeof(Database).Assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            await c.ExecuteAsync(await reader.ReadToEndAsync(ct));
            await c.ExecuteAsync($"PRAGMA user_version = {version};");
        }
    }
}
