using System.Text.Json;
using Dapper;
using PaperAi.Plugins;

namespace PaperAi.Core.Storage;

/// <summary>Configured sources and the editions that read them.</summary>
public sealed class SourceRepository(Database db, TimeProvider time)
{
    private const string Columns =
        """
        id, plugin_id, name, settings_json, enabled, cursor, created_at, last_fetch_at, last_status, last_error, last_item_count,
        (SELECT group_concat(edition_id, char(31)) FROM edition_sources es WHERE es.source_id = sources.id) AS editions
        """;

    /// <summary>All sources, shared by the editions.</summary>
    public async Task<IReadOnlyList<SourceRecord>> ListAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition($"SELECT {Columns} FROM sources ORDER BY id", cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    /// <summary>The sources an edition reads.</summary>
    public async Task<IReadOnlyList<SourceRecord>> ListForEditionAsync(string editionId, CancellationToken ct) =>
        (await ListAsync(ct)).Where(s => s.Editions.Contains(editionId)).ToList();

    public async Task<SourceRecord?> GetAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<Row>(
            new CommandDefinition($"SELECT {Columns} FROM sources WHERE id = @id", new { id }, cancellationToken: ct));
        return row is null ? null : Map(row);
    }

    /// <summary>Adds a source read by the given editions. Returns its id.</summary>
    public async Task<long> AddAsync(string pluginId, string name, SettingsValues settings, IReadOnlyCollection<string> editionIds, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO sources (plugin_id, name, settings_json, enabled, created_at)
            VALUES (@pluginId, @name, @settings, 1, @now)
            RETURNING id
            """,
            new { pluginId, name, settings = SerializeSettings(settings), now = Time.ToMs(time.GetUtcNow()) }, tx);
        foreach (var editionId in editionIds.Distinct())
        {
            await c.ExecuteAsync("INSERT INTO edition_sources (edition_id, source_id) VALUES (@editionId, @id)",
                new { editionId, id }, tx);
        }

        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>Makes the source read by exactly the given editions.</summary>
    public async Task SetEditionsAsync(long sourceId, IReadOnlyCollection<string> editionIds, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync("DELETE FROM edition_sources WHERE source_id = @sourceId", new { sourceId }, tx);
        foreach (var editionId in editionIds.Distinct())
        {
            await c.ExecuteAsync("INSERT INTO edition_sources (edition_id, source_id) VALUES (@editionId, @sourceId)",
                new { editionId, sourceId }, tx);
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>Adds the source to the edition or takes it out.</summary>
    public async Task SetInEditionAsync(long sourceId, string editionId, bool member, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            member
                ? "INSERT OR IGNORE INTO edition_sources (edition_id, source_id) VALUES (@editionId, @sourceId)"
                : "DELETE FROM edition_sources WHERE edition_id = @editionId AND source_id = @sourceId",
            new { editionId, sourceId }, cancellationToken: ct));
    }

    /// <summary>Updates user-editable fields. Changing settings resets the cursor so the source is read afresh.</summary>
    public async Task UpdateAsync(long id, string name, SettingsValues settings, bool enabled, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            UPDATE sources
            SET name = @name,
                enabled = @enabled,
                cursor = CASE WHEN settings_json = @settings THEN cursor ELSE NULL END,
                settings_json = @settings
            WHERE id = @id
            """,
            new { id, name, settings = SerializeSettings(settings), enabled }, cancellationToken: ct));
    }

    public async Task DeleteAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM sources WHERE id = @id", new { id }, cancellationToken: ct));
    }

    public async Task UpdateCursorAsync(long id, string cursor, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE sources SET cursor = @cursor WHERE id = @id", new { id, cursor }, cancellationToken: ct));
    }

    public async Task RecordFetchAsync(long id, bool ok, string? error, int itemCount, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            UPDATE sources
            SET last_fetch_at = @now, last_status = @status, last_error = @error, last_item_count = @itemCount
            WHERE id = @id
            """,
            new { id, now = Time.ToMs(time.GetUtcNow()), status = ok ? "ok" : "error", error, itemCount },
            cancellationToken: ct));
    }

    internal static string SerializeSettings(SettingsValues settings) =>
        JsonSerializer.Serialize(settings.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value));

    private static SourceRecord Map(Row r) => new SourceRecord(
        r.id,
        r.plugin_id,
        r.name,
        new SettingsValues(JsonSerializer.Deserialize<Dictionary<string, string?>>(r.settings_json) ?? []),
        r.enabled != 0,
        r.cursor,
        Time.FromMs(r.created_at),
        Time.FromMs(r.last_fetch_at),
        r.last_status,
        r.last_error,
        r.last_item_count is null ? null : (int)r.last_item_count.Value)
    {
        Editions = string.IsNullOrEmpty(r.editions) ? [] : r.editions.Split('\u001f').Order(StringComparer.Ordinal).ToList(),
    };

#pragma warning disable IDE1006 // Column names
    private sealed class Row
    {
        public long id { get; set; }
        public string plugin_id { get; set; } = "";
        public string name { get; set; } = "";
        public string settings_json { get; set; } = "{}";
        public long enabled { get; set; }
        public string? cursor { get; set; }
        public long created_at { get; set; }
        public long? last_fetch_at { get; set; }
        public string? last_status { get; set; }
        public string? last_error { get; set; }
        public long? last_item_count { get; set; }
        public string? editions { get; set; }
    }
#pragma warning restore IDE1006
}
