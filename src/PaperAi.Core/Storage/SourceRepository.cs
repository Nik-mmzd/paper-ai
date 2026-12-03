using System.Text.Json;
using Dapper;
using PaperAi.Plugins;

namespace PaperAi.Core.Storage;

/// <summary>Configured sources.</summary>
public sealed class SourceRepository(Database db, TimeProvider time)
{
    private const string Columns =
        "id, plugin_id, name, settings_json, enabled, cursor, created_at, last_fetch_at, last_status, last_error, last_item_count";

    public async Task<IReadOnlyList<SourceRecord>> ListAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition($"SELECT {Columns} FROM sources ORDER BY id", cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    public async Task<SourceRecord?> GetAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<Row>(
            new CommandDefinition($"SELECT {Columns} FROM sources WHERE id = @id", new { id }, cancellationToken: ct));
        return row is null ? null : Map(row);
    }

    public async Task<long> AddAsync(string pluginId, string name, SettingsValues settings, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO sources (plugin_id, name, settings_json, enabled, created_at)
            VALUES (@pluginId, @name, @settings, 1, @now)
            RETURNING id
            """,
            new { pluginId, name, settings = SerializeSettings(settings), now = Time.ToMs(time.GetUtcNow()) },
            cancellationToken: ct));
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

    private static SourceRecord Map(Row r) => new(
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
        r.last_item_count is null ? null : (int)r.last_item_count.Value);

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
    }
#pragma warning restore IDE1006
}
