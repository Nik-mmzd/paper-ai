using Dapper;

namespace PaperAi.Core.Storage;

/// <summary>The run log.</summary>
public sealed class RunRepository(Database db, TimeProvider time)
{
    public async Task<long> StartAsync(RunTrigger trigger, RunMode mode, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO runs (started_at, trigger, mode, period_from, period_to, status)
            VALUES (@now, @trigger, @mode, @from, @to, 'running')
            RETURNING id
            """,
            new
            {
                now = Time.ToMs(time.GetUtcNow()),
                trigger = IssueRepository.ToDb(trigger),
                mode = IssueRepository.ToDb(mode),
                from = Time.ToMs(from),
                to = Time.ToMs(to),
            }, cancellationToken: ct));
    }

    /// <summary>Records the outcome. Not cancellable on purpose: the log must be written even after cancellation.</summary>
    public async Task FinishAsync(
        long id, RunStatus status, string? error, string countersJson, long promptTokens, long completionTokens, long? issueId)
    {
        await using var c = await db.OpenAsync(CancellationToken.None);
        await c.ExecuteAsync(
            """
            UPDATE runs
            SET finished_at = @now, status = @status, error = @error, counters_json = @countersJson,
                prompt_tokens = @promptTokens, completion_tokens = @completionTokens, issue_id = @issueId
            WHERE id = @id
            """,
            new
            {
                id,
                now = Time.ToMs(time.GetUtcNow()),
                status = status.ToString().ToLowerInvariant(),
                error,
                countersJson,
                promptTokens,
                completionTokens,
                issueId,
            });
    }

    public async Task<IReadOnlyList<RunRecord>> ListAsync(int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            """
            SELECT id, started_at, finished_at, trigger, mode, period_from, period_to, status, error, counters_json,
                   prompt_tokens, completion_tokens, issue_id
            FROM runs ORDER BY started_at DESC, id DESC LIMIT @limit
            """, new { limit }, cancellationToken: ct));
        return rows.Select(r => new RunRecord(
            r.id, Time.FromMs(r.started_at), Time.FromMs(r.finished_at),
            IssueRepository.TriggerFromDb(r.trigger), IssueRepository.ModeFromDb(r.mode),
            Time.FromMs(r.period_from), Time.FromMs(r.period_to),
            Enum.TryParse<RunStatus>(r.status, ignoreCase: true, out var s) ? s : RunStatus.Failed,
            r.error, r.counters_json, r.prompt_tokens, r.completion_tokens, r.issue_id)).ToList();
    }

    /// <summary>Marks runs left in the running state by a crash as failed.</summary>
    public async Task FailAbandonedAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE runs SET status = 'failed', error = 'Interrupted', finished_at = @now WHERE status = 'running'",
            new { now = Time.ToMs(time.GetUtcNow()) }, cancellationToken: ct));
    }

#pragma warning disable IDE1006 // Column names
    private sealed class Row
    {
        public long id { get; set; }
        public long started_at { get; set; }
        public long? finished_at { get; set; }
        public string trigger { get; set; } = "";
        public string mode { get; set; } = "";
        public long? period_from { get; set; }
        public long? period_to { get; set; }
        public string status { get; set; } = "";
        public string? error { get; set; }
        public string counters_json { get; set; } = "{}";
        public long prompt_tokens { get; set; }
        public long completion_tokens { get; set; }
        public long? issue_id { get; set; }
    }
#pragma warning restore IDE1006
}
