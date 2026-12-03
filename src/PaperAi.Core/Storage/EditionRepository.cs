using Dapper;

namespace PaperAi.Core.Storage;

/// <summary>What the database keeps for an edition beyond its settings: source membership, issues and analyses.</summary>
public sealed class EditionRepository(Database db)
{
    /// <summary>Makes the copy read the same sources as the original.</summary>
    public async Task CopySourcesAsync(string fromEditionId, string toEditionId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            INSERT OR IGNORE INTO edition_sources (edition_id, source_id)
            SELECT @toEditionId, source_id FROM edition_sources WHERE edition_id = @fromEditionId
            """,
            new { fromEditionId, toEditionId }, cancellationToken: ct));
    }

    /// <summary>
    /// Deletes the issues of the edition (with the record of which posts they took), its analyses and its source
    /// membership. Sources, posts and the run log stay: the run log counts the money spent.
    /// </summary>
    public async Task DeleteAsync(string editionId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync("DELETE FROM issues WHERE edition_id = @editionId", new { editionId }, tx);
        await c.ExecuteAsync("DELETE FROM item_analyses WHERE edition_id = @editionId", new { editionId }, tx);
        await c.ExecuteAsync("DELETE FROM edition_sources WHERE edition_id = @editionId", new { editionId }, tx);
        await c.ExecuteAsync("DELETE FROM app_state WHERE key = @key", new { key = AppStateRepository.ScheduleCheckedUntil(editionId) }, tx);
        await tx.CommitAsync(ct);
    }
}
