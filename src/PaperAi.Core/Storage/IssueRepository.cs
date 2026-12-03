using System.Text.Json;
using Dapper;
using PaperAi.Core.Issues;

namespace PaperAi.Core.Storage;

/// <summary>Finished issues and the posts they consumed.</summary>
public sealed class IssueRepository(Database db)
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    // Issues joined with the run that made them, for the money spent.
    private const string SummaryColumns =
        """
        i.id, i.edition_id, i.number, i.created_at, i.period_from, i.period_to, i.mode, i.trigger, i.language, i.pdf_path, i.markdown_path,
        r.prompt_tokens, r.completion_tokens, r.cost_usd, r.cost_complete
        """;

    private const string SummaryFrom = "issues i LEFT JOIN runs r ON r.id = i.run_id";

    /// <summary>
    /// Stores an issue of an edition with the next number of the edition and records which posts it consumed.
    /// Returns the issue id and the issue with its number.
    /// </summary>
    public async Task<(long Id, IssueData Issue)> CreateAsync(
        long? runId,
        string editionId,
        RunMode mode,
        RunTrigger trigger,
        IssueData issue,
        IReadOnlyCollection<(long ItemId, string Role)> items,
        CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var number = await c.ExecuteScalarAsync<long>(
            "SELECT COALESCE(MAX(number), 0) + 1 FROM issues WHERE edition_id = @editionId", new { editionId }, tx);
        issue = issue with { Number = number };
        var id = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO issues (run_id, edition_id, number, created_at, period_from, period_to, mode, trigger, language, data_json)
            VALUES (@runId, @editionId, @number, @createdAt, @from, @to, @mode, @trigger, @language, @data)
            RETURNING id
            """,
            new
            {
                runId,
                editionId,
                number,
                createdAt = Time.ToMs(issue.CreatedAt),
                from = Time.ToMs(issue.PeriodFrom),
                to = Time.ToMs(issue.PeriodTo),
                mode = ToDb(mode),
                trigger = ToDb(trigger),
                language = issue.Language,
                data = JsonSerializer.Serialize(issue, JsonOptions),
            }, tx);

        foreach (var (itemId, role) in items)
        {
            await c.ExecuteAsync(
                "INSERT OR REPLACE INTO issue_items (issue_id, item_id, role) VALUES (@id, @itemId, @role)",
                new { id, itemId, role }, tx);
        }

        await tx.CommitAsync(ct);
        return (id, issue);
    }

    public async Task<IssueData?> GetDataAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var json = await c.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT data_json FROM issues WHERE id = @id", new { id }, cancellationToken: ct));
        return json is null ? null : JsonSerializer.Deserialize<IssueData>(json, JsonOptions);
    }

    public async Task<IssueSummary?> GetSummaryAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"SELECT {SummaryColumns} FROM {SummaryFrom} WHERE i.id = @id", new { id }, cancellationToken: ct));
        return row is null ? null : Map(row);
    }

    /// <summary>The latest issues of an edition, or of all editions when <paramref name="editionId"/> is <c>null</c>.</summary>
    public async Task<IReadOnlyList<IssueSummary>> ListAsync(string? editionId, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            $"""
            SELECT {SummaryColumns} FROM {SummaryFrom}
            {(editionId is null ? "" : "WHERE i.edition_id = @editionId")}
            ORDER BY i.created_at DESC, i.id DESC LIMIT @limit
            """,
            new { editionId, limit }, cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    /// <summary>Number of issues of every edition that has any.</summary>
    public async Task<IReadOnlyDictionary<string, int>> CountByEditionAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<(string EditionId, long Count)>(new CommandDefinition(
            "SELECT edition_id, COUNT(*) FROM issues GROUP BY edition_id", cancellationToken: ct));
        return rows.ToDictionary(r => r.EditionId, r => (int)r.Count);
    }

    public async Task SetOutputPathsAsync(long id, string? pdfPath, string? markdownPath, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            UPDATE issues
            SET pdf_path = COALESCE(@pdfPath, pdf_path), markdown_path = COALESCE(@markdownPath, markdown_path)
            WHERE id = @id
            """,
            new { id, pdfPath, markdownPath }, cancellationToken: ct));
    }

    /// <summary>Headlines of the edition's issues created since <paramref name="since"/>, used to suppress repeats.</summary>
    public async Task<IReadOnlyList<string>> GetRecentHeadlinesAsync(string editionId, DateTimeOffset since, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var jsons = await c.QueryAsync<string>(new CommandDefinition(
            "SELECT data_json FROM issues WHERE edition_id = @editionId AND created_at >= @since ORDER BY created_at DESC",
            new { editionId, since = Time.ToMs(since) }, cancellationToken: ct));

        var result = new List<string>();
        foreach (var json in jsons)
        {
            var issue = JsonSerializer.Deserialize<IssueData>(json, JsonOptions);
            if (issue is null)
                continue;
            if (issue.Lead is not null)
                result.Add(issue.Lead.Title);
            result.AddRange(issue.Sections.SelectMany(s => s.Notes).Select(n => n.Title));
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Post ids and roles recorded for an issue.</summary>
    public async Task<IReadOnlyList<(long ItemId, string Role)>> GetItemsAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<(long, string)>(new CommandDefinition(
            "SELECT item_id, role FROM issue_items WHERE issue_id = @id", new { id }, cancellationToken: ct));
        return rows.ToList();
    }

    internal static string ToDb(RunMode mode) => mode == RunMode.Period ? "period" : "since_last";

    internal static RunMode ModeFromDb(string value) => value == "period" ? RunMode.Period : RunMode.SinceLastRun;

    internal static string ToDb(RunTrigger trigger) => trigger switch
    {
        RunTrigger.Scheduled => "scheduled",
        RunTrigger.CommandLine => "command_line",
        RunTrigger.Cli => "cli",
        _ => "manual",
    };

    internal static RunTrigger TriggerFromDb(string value) => value switch
    {
        "scheduled" => RunTrigger.Scheduled,
        "command_line" => RunTrigger.CommandLine,
        "cli" => RunTrigger.Cli,
        _ => RunTrigger.Manual,
    };

    private static IssueSummary Map(Row r) => new(
        r.id, r.edition_id, r.number, Time.FromMs(r.created_at), Time.FromMs(r.period_from), Time.FromMs(r.period_to),
        ModeFromDb(r.mode), TriggerFromDb(r.trigger), r.language, r.pdf_path, r.markdown_path,
        r.prompt_tokens is null ? null : new Llm.UsageTotals(r.prompt_tokens.Value, r.completion_tokens ?? 0, (decimal)(r.cost_usd ?? 0), (r.cost_complete ?? 1) != 0));

#pragma warning disable IDE1006 // Column names
    private sealed class Row
    {
        public long id { get; set; }
        public string edition_id { get; set; } = "";
        public long number { get; set; }
        public long created_at { get; set; }
        public long period_from { get; set; }
        public long period_to { get; set; }
        public string mode { get; set; } = "";
        public string trigger { get; set; } = "";
        public string language { get; set; } = "";
        public string? pdf_path { get; set; }
        public string? markdown_path { get; set; }
        public long? prompt_tokens { get; set; }
        public long? completion_tokens { get; set; }
        public double? cost_usd { get; set; }
        public long? cost_complete { get; set; }
    }
#pragma warning restore IDE1006
}
