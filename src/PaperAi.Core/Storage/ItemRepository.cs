using System.Text.Json;
using Dapper;
using PaperAi.Plugins;

namespace PaperAi.Core.Storage;

/// <summary>Cached posts.</summary>
public sealed class ItemRepository(Database db, TimeProvider time)
{
    private const string Columns =
        """
        id, source_id, external_id, published_at, fetched_at, url, title, text, links_json, reply_to_external_id,
        context_only, needs_full_text, full_text, full_text_status, rule_verdict, rule_reason,
        analysis_hash, analysis_verdict, analysis_json
        """;

    /// <summary>Stores fetched items; existing ones are updated in place. Returns how many were new.</summary>
    public async Task<int> UpsertAsync(long sourceId, IReadOnlyList<NewsItem> items, CancellationToken ct)
    {
        if (items.Count == 0)
            return 0;

        var now = Time.ToMs(time.GetUtcNow());
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var added = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var p = new
            {
                sourceId,
                externalId = item.ExternalId,
                publishedAt = Time.ToMs(item.PublishedAt),
                fetchedAt = now,
                url = item.Url,
                title = item.Title,
                text = item.Text,
                links = JsonSerializer.Serialize(item.Links),
                replyTo = item.ReplyToExternalId,
                contextOnly = item.ContextOnly,
                needsFullText = item.NeedsFullText,
            };

            var inserted = await c.ExecuteAsync(
                """
                INSERT INTO items (source_id, external_id, published_at, fetched_at, url, title, text, links_json,
                                   reply_to_external_id, context_only, needs_full_text)
                VALUES (@sourceId, @externalId, @publishedAt, @fetchedAt, @url, @title, @text, @links,
                        @replyTo, @contextOnly, @needsFullText)
                ON CONFLICT (source_id, external_id) DO NOTHING
                """, p, tx);

            if (inserted > 0)
            {
                added++;
                continue;
            }

            await c.ExecuteAsync(
                """
                UPDATE items
                SET url = @url, title = @title, text = @text, links_json = @links, reply_to_external_id = @replyTo,
                    context_only = MIN(context_only, @contextOnly), needs_full_text = @needsFullText
                WHERE source_id = @sourceId AND external_id = @externalId
                """, p, tx);
        }

        await tx.CommitAsync(ct);
        return added;
    }

    /// <summary>
    /// Posts published in [<paramref name="from"/>, <paramref name="to"/>] that are not context-only;
    /// unless <paramref name="includeIssued"/>, posts already consumed by an issue are skipped.
    /// </summary>
    public async Task<IReadOnlyList<StoredItem>> GetWindowAsync(
        DateTimeOffset from, DateTimeOffset to, bool includeIssued, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var sql = $"""
            SELECT {Columns} FROM items
            WHERE published_at >= @from AND published_at <= @to AND context_only = 0
            {(includeIssued ? "" : "AND NOT EXISTS (SELECT 1 FROM issue_items ii WHERE ii.item_id = items.id)")}
            ORDER BY published_at DESC, id DESC
            """;
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            sql, new { from = Time.ToMs(from), to = Time.ToMs(to) }, cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    /// <summary>Loads posts by external id within one source.</summary>
    public async Task<IReadOnlyList<StoredItem>> GetByExternalIdsAsync(
        long sourceId, IReadOnlyCollection<string> externalIds, CancellationToken ct)
    {
        if (externalIds.Count == 0)
            return [];
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            $"SELECT {Columns} FROM items WHERE source_id = @sourceId AND external_id IN @externalIds",
            new { sourceId, externalIds }, cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    public async Task<StoredItem?> GetAsync(long id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"SELECT {Columns} FROM items WHERE id = @id", new { id }, cancellationToken: ct));
        return row is null ? null : Map(row);
    }

    public async Task SaveRuleVerdictsAsync(IReadOnlyCollection<(long Id, string Verdict, string? Reason)> verdicts, CancellationToken ct)
    {
        if (verdicts.Count == 0)
            return;
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        foreach (var (id, verdict, reason) in verdicts)
        {
            await c.ExecuteAsync(
                "UPDATE items SET rule_verdict = @verdict, rule_reason = @reason WHERE id = @id",
                new { id, verdict, reason }, tx);
        }

        await tx.CommitAsync(ct);
    }

    public async Task SaveFullTextAsync(long id, string? fullText, string status, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE items SET full_text = @fullText, full_text_status = @status WHERE id = @id",
            new { id, fullText, status }, cancellationToken: ct));
    }

    public async Task SaveAnalysisAsync(long id, string hash, string verdict, string json, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE items SET analysis_hash = @hash, analysis_verdict = @verdict, analysis_json = @json WHERE id = @id",
            new { id, hash, verdict, json }, cancellationToken: ct));
    }

    /// <summary>Deletes posts published and fetched before <paramref name="cutoff"/>. Issues keep their data.</summary>
    public async Task<int> PurgeAsync(DateTimeOffset cutoff, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var ms = Time.ToMs(cutoff);
        return await c.ExecuteAsync(new CommandDefinition(
            "DELETE FROM items WHERE published_at < @ms AND fetched_at < @ms", new { ms }, cancellationToken: ct));
    }

    /// <summary>
    /// Posts published since <paramref name="since"/> that did not become notes: ads, posts the model skipped and
    /// repeats. Newest first. Context-only ancestors are left out.
    /// </summary>
    public async Task<IReadOnlyList<FilteredItem>> ListFilteredAsync(DateTimeOffset since, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        // A run that publishes nothing records no roles, so verdicts stored on the post count as well.
        var rows = await c.QueryAsync<FilteredRow>(new CommandDefinition(
            """
            SELECT i.id, s.name AS source_name, i.published_at, i.url, i.title, substr(i.text, 1, 600) AS text,
                   i.rule_verdict, i.rule_reason, i.analysis_verdict,
                   (SELECT ii.role FROM issue_items ii WHERE ii.item_id = i.id ORDER BY ii.issue_id DESC LIMIT 1) AS role
            FROM items i
            JOIN sources s ON s.id = i.source_id
            WHERE i.published_at >= @since AND i.context_only = 0
              AND (i.rule_verdict = 'ad' OR i.analysis_verdict IN ('ad', 'skip')
                   OR EXISTS (SELECT 1 FROM issue_items ii WHERE ii.item_id = i.id AND ii.role IN ('duplicate', 'dropped', 'cut')))
            ORDER BY i.published_at DESC, i.id DESC
            LIMIT @limit
            """,
            new { since = Time.ToMs(since), limit }, cancellationToken: ct));

        var result = new List<FilteredItem>();
        foreach (var r in rows)
        {
            if (FilteredItem.Classify(r.rule_verdict, r.role, r.analysis_verdict) is not { } outcome)
                continue;
            result.Add(new FilteredItem(
                r.id, r.source_name, Time.FromMs(r.published_at), r.url, r.title, r.text, outcome,
                outcome == FilterOutcome.AdByRule ? r.rule_reason : null));
        }

        return result;
    }

    /// <summary>Article downloads per source among posts fetched since <paramref name="since"/>.</summary>
    public async Task<IReadOnlyDictionary<long, FullTextStats>> GetFullTextStatsAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<(long SourceId, long Ok, long Failed, long Blocked)>(new CommandDefinition(
            """
            SELECT source_id,
                   SUM(full_text_status = 'ok'), SUM(full_text_status = 'failed'), SUM(full_text_status = 'blocked')
            FROM items
            WHERE fetched_at >= @since AND full_text_status IS NOT NULL
            GROUP BY source_id
            """,
            new { since = Time.ToMs(since) }, cancellationToken: ct));
        return rows.ToDictionary(r => r.SourceId, r => new FullTextStats((int)r.Ok, (int)r.Failed, (int)r.Blocked));
    }

    public async Task<long> CountAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition("SELECT COUNT(*) FROM items", cancellationToken: ct));
    }

    private static StoredItem Map(Row r) => new()
    {
        Id = r.id,
        SourceId = r.source_id,
        ExternalId = r.external_id,
        PublishedAt = Time.FromMs(r.published_at),
        FetchedAt = Time.FromMs(r.fetched_at),
        Url = r.url,
        Title = r.title,
        Text = r.text,
        Links = JsonSerializer.Deserialize<List<string>>(r.links_json) ?? [],
        ReplyToExternalId = r.reply_to_external_id,
        ContextOnly = r.context_only != 0,
        NeedsFullText = r.needs_full_text != 0,
        FullText = r.full_text,
        FullTextStatus = r.full_text_status,
        RuleVerdict = r.rule_verdict,
        RuleReason = r.rule_reason,
        AnalysisHash = r.analysis_hash,
        AnalysisVerdict = r.analysis_verdict,
        AnalysisJson = r.analysis_json,
    };

#pragma warning disable IDE1006 // Column names
    private sealed class FilteredRow
    {
        public long id { get; set; }
        public string source_name { get; set; } = "";
        public long published_at { get; set; }
        public string? url { get; set; }
        public string? title { get; set; }
        public string text { get; set; } = "";
        public string? rule_verdict { get; set; }
        public string? rule_reason { get; set; }
        public string? analysis_verdict { get; set; }
        public string? role { get; set; }
    }

    private sealed class Row
    {
        public long id { get; set; }
        public long source_id { get; set; }
        public string external_id { get; set; } = "";
        public long published_at { get; set; }
        public long fetched_at { get; set; }
        public string? url { get; set; }
        public string? title { get; set; }
        public string text { get; set; } = "";
        public string links_json { get; set; } = "[]";
        public string? reply_to_external_id { get; set; }
        public long context_only { get; set; }
        public long needs_full_text { get; set; }
        public string? full_text { get; set; }
        public string? full_text_status { get; set; }
        public string? rule_verdict { get; set; }
        public string? rule_reason { get; set; }
        public string? analysis_hash { get; set; }
        public string? analysis_verdict { get; set; }
        public string? analysis_json { get; set; }
    }
#pragma warning restore IDE1006
}
