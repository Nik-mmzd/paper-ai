using Dapper;

namespace PaperAi.Core.Storage;

/// <summary>The run log.</summary>
public sealed class RunRepository(Database db, TimeProvider time)
{
    public async Task<long> StartAsync(string editionId, RunTrigger trigger, RunMode mode, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO runs (edition_id, started_at, trigger, mode, period_from, period_to, status)
            VALUES (@editionId, @now, @trigger, @mode, @from, @to, 'running')
            RETURNING id
            """,
            new
            {
                editionId,
                now = Time.ToMs(time.GetUtcNow()),
                trigger = IssueRepository.ToDb(trigger),
                mode = IssueRepository.ToDb(mode),
                from = Time.ToMs(from),
                to = Time.ToMs(to),
            }, cancellationToken: ct));
    }

    /// <summary>Records the outcome. Not cancellable on purpose: the log must be written even after cancellation.</summary>
    public async Task FinishAsync(long id, RunStatus status, string? error, string countersJson, Llm.UsageTotals usage, long? issueId)
    {
        await using var c = await db.OpenAsync(CancellationToken.None);
        await c.ExecuteAsync(
            """
            UPDATE runs
            SET finished_at = @now, status = @status, error = @error, counters_json = @countersJson,
                prompt_tokens = @promptTokens, completion_tokens = @completionTokens, issue_id = @issueId,
                cost_usd = @costUsd, cost_complete = @costComplete
            WHERE id = @id
            """,
            new
            {
                id,
                now = Time.ToMs(time.GetUtcNow()),
                status = status.ToString().ToLowerInvariant(),
                error,
                countersJson,
                promptTokens = usage.PromptTokens,
                completionTokens = usage.CompletionTokens,
                issueId,
                costUsd = (double)usage.CostUsd,
                costComplete = usage.CostComplete,
            });
    }

    /// <summary>The latest runs of an edition, or of all editions when <paramref name="editionId"/> is <c>null</c>.</summary>
    public async Task<IReadOnlyList<RunRecord>> ListAsync(string? editionId, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            $"""
            SELECT id, edition_id, started_at, finished_at, trigger, mode, period_from, period_to, status, error, counters_json,
                   prompt_tokens, completion_tokens, issue_id, cost_usd, cost_complete,
                   (SELECT number FROM issues WHERE issues.id = runs.issue_id) AS issue_number
            FROM runs
            {(editionId is null ? "" : "WHERE edition_id = @editionId")}
            ORDER BY started_at DESC, id DESC LIMIT @limit
            """, new { editionId, limit }, cancellationToken: ct));
        return rows.Select(r => new RunRecord(
            r.id, r.edition_id, Time.FromMs(r.started_at), Time.FromMs(r.finished_at),
            IssueRepository.TriggerFromDb(r.trigger), IssueRepository.ModeFromDb(r.mode),
            Time.FromMs(r.period_from), Time.FromMs(r.period_to),
            Enum.TryParse<RunStatus>(r.status, ignoreCase: true, out var s) ? s : RunStatus.Failed,
            r.error, r.counters_json, r.prompt_tokens, r.completion_tokens, r.issue_id, (decimal)r.cost_usd, r.cost_complete != 0,
            r.issue_number)).ToList();
    }

    /// <summary>Tokens and money spent by the runs of all editions started since <paramref name="since"/>.</summary>
    public async Task<Llm.UsageTotals> GetUsageSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleAsync<(long? Prompt, long? Completion, double? Cost, long? Complete)>(new CommandDefinition(
            """
            SELECT SUM(prompt_tokens), SUM(completion_tokens), SUM(cost_usd), MIN(cost_complete)
            FROM runs WHERE started_at >= @since
            """, new { since = Time.ToMs(since) }, cancellationToken: ct));
        return new Llm.UsageTotals(row.Prompt ?? 0, row.Completion ?? 0, (decimal)(row.Cost ?? 0), (row.Complete ?? 1) != 0);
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
        public string edition_id { get; set; } = "";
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
        public double cost_usd { get; set; }
        public long cost_complete { get; set; } = 1;
        public long? issue_number { get; set; }
    }
#pragma warning restore IDE1006
}
