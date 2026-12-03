using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Infrastructure;

public class DatabaseTests
{
    [Fact]
    public async Task Migrates_empty_database_to_latest_version()
    {
        using var temp = new TempDirectory();
        var db = new Database(temp.Combine("sub", "paperai.db"), NullLogger<Database>.Instance);
        var ct = TestContext.Current.CancellationToken;

        await db.MigrateAsync(ct);

        await using var c = await db.OpenAsync(ct);
        Assert.Equal(Database.LatestVersion, await c.ExecuteScalarAsync<long>("PRAGMA user_version;"));
        var tables = (await c.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table'")).ToHashSet();
        Assert.Superset(new HashSet<string> { "sources", "items", "issues", "issue_items", "runs" }, tables);
    }

    [Fact]
    public async Task Migration_is_idempotent()
    {
        using var temp = new TempDirectory();
        var db = new Database(temp.Combine("paperai.db"), NullLogger<Database>.Instance);
        var ct = TestContext.Current.CancellationToken;

        await db.MigrateAsync(ct);
        await db.MigrateAsync(ct);

        await using var c = await db.OpenAsync(ct);
        Assert.Equal(Database.LatestVersion, await c.ExecuteScalarAsync<long>("PRAGMA user_version;"));
    }

    [Fact]
    public async Task Foreign_keys_are_enforced()
    {
        using var temp = new TempDirectory();
        var db = new Database(temp.Combine("paperai.db"), NullLogger<Database>.Instance);
        var ct = TestContext.Current.CancellationToken;
        await db.MigrateAsync(ct);

        await using var c = await db.OpenAsync(ct);
        await Assert.ThrowsAnyAsync<Exception>(() => c.ExecuteAsync(
            "INSERT INTO items (source_id, external_id, published_at, fetched_at, text) VALUES (42, 'x', 0, 0, 't')"));
    }

    [Fact]
    public void Migrations_are_numbered_consecutively()
    {
        var versions = Database.GetMigrations().Select(m => m.Version).ToList();

        Assert.Equal(Enumerable.Range(1, versions.Count), versions);
    }
}
