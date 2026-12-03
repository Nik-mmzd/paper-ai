using Dapper;

namespace PaperAi.Core.Storage;

/// <summary>Small named values kept between starts (table <c>app_state</c>).</summary>
public sealed class AppStateRepository(Database db)
{
    /// <summary>How far the scheduler has looked for due runs of an edition, Unix milliseconds.</summary>
    public static string ScheduleCheckedUntil(string editionId) => "schedule.checked_until." + editionId;

    /// <summary>Set once the user was told that closing the window keeps the application in the tray.</summary>
    public const string TrayHintShown = "tray.hint_shown";

    /// <summary>Returns the value, or <c>null</c> when it was never set.</summary>
    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT value FROM app_state WHERE key = @key", new { key }, cancellationToken: ct));
    }

    /// <summary>Stores the value.</summary>
    public async Task SetAsync(string key, string value, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "INSERT INTO app_state (key, value) VALUES (@key, @value) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
            new { key, value }, cancellationToken: ct));
    }

    /// <summary>Forgets the value.</summary>
    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM app_state WHERE key = @key", new { key }, cancellationToken: ct));
    }

    /// <summary>Reads a moment stored with <see cref="SetTimeAsync"/>.</summary>
    public async Task<DateTimeOffset?> GetTimeAsync(string key, CancellationToken ct) =>
        long.TryParse(await GetAsync(key, ct), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ms)
            ? Time.FromMs(ms)
            : null;

    /// <summary>Stores a moment as Unix milliseconds.</summary>
    public Task SetTimeAsync(string key, DateTimeOffset value, CancellationToken ct) =>
        SetAsync(key, Time.ToMs(value).ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
}
