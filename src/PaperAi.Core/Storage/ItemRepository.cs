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
        context_only, needs_full_text, full_text, full_text_status, rule_verdict, rule_reason
        """;

    // Sources the edition reads.
    private const string InEdition = "source_id IN (SELECT source_id FROM edition_sources WHERE edition_id = @editionId)";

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
    /// Posts of the edition's sources published in [<paramref name="from"/>, <paramref name="to"/>] that are not
    /// context-only; unless <paramref name="includeIssued"/>, posts already consumed by an issue of the edition are
    /// skipped. Another edition taking a post does not consume it here.
    /// </summary>
    public async Task<IReadOnlyList<StoredItem>> GetWindowAsync(
        string editionId, DateTimeOffset from, DateTimeOffset to, bool includeIssued, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var sql = $"""
            SELECT {Columns} FROM items
            WHERE published_at >= @from AND published_at <= @to AND context_only = 0 AND {InEdition}
            {(includeIssued ? "" : """
                AND NOT EXISTS (SELECT 1 FROM issue_items ii JOIN issues s ON s.id = ii.issue_id
                                WHERE ii.item_id = items.id AND s.edition_id = @editionId)
                """)}
            ORDER BY published_at DESC, id DESC
            """;
        var rows = await c.QueryAsync<Row>(new CommandDefinition(
            sql, new { editionId, from = Time.ToMs(from), to = Time.ToMs(to) }, cancellationToken: ct));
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

    /// <summary>Stores the analysis of a post for an edition, replacing the edition's earlier one.</summary>
    public async Task SaveAnalysisAsync(long id, string editionId, string hash, string verdict, string json, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO item_analyses (item_id, edition_id, hash, verdict, json) VALUES (@id, @editionId, @hash, @verdict, @json)
            ON CONFLICT (item_id, edition_id) DO UPDATE SET hash = excluded.hash, verdict = excluded.verdict, json = excluded.json
            """,
            new { id, editionId, hash, verdict, json }, cancellationToken: ct));
    }

    /// <summary>
    /// Stored analyses of the posts by any edition, as answers to reuse: the analysis is found by its hash.
    /// </summary>
    public async Task<AnalysisCache> GetAnalysesAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var cache = new AnalysisCache();
        if (ids.Count == 0)
            return cache;
        await using var c = await db.OpenAsync(ct);
        foreach (var chunk in ids.Distinct().Chunk(500))
        {
            var rows = await c.QueryAsync<(long ItemId, string EditionId, string Hash, string Json)>(new CommandDefinition(
                "SELECT item_id, edition_id, hash, json FROM item_analyses WHERE item_id IN @chunk", new { chunk }, cancellationToken: ct));
            foreach (var (itemId, editionId, hash, json) in rows)
                cache.Add(itemId, editionId, hash, json);
        }

        return cache;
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
    /// Posts of the edition's sources published since <paramref name="since"/> that did not become notes of the
    /// edition: ads, posts its model skipped, repeats and posts below the cut, also from collections that made no issue.
    /// Newest first. Context-only ancestors are left out.
    /// </summary>
    public async Task<IReadOnlyList<FilteredItem>> ListFilteredAsync(string editionId, DateTimeOffset since, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        // A run that publishes nothing records no roles, so verdicts stored for the post count as well.
        var rows = await c.QueryAsync<FilteredRow>(new CommandDefinition(
            """
            WITH edition_roles AS (
                SELECT ii.item_id, ii.issue_id, ii.role FROM issue_items ii
                JOIN issues s ON s.id = ii.issue_id
                WHERE s.edition_id = @editionId)
            SELECT i.id, s.name AS source_name, i.published_at, i.url, i.title, substr(i.text, 1, 600) AS text,
                   i.rule_verdict, i.rule_reason, a.verdict AS analysis_verdict,
                   (SELECT r.role FROM edition_roles r WHERE r.item_id = i.id ORDER BY r.issue_id DESC LIMIT 1) AS role
            FROM items i
            JOIN sources s ON s.id = i.source_id
            JOIN edition_sources es ON es.source_id = i.source_id AND es.edition_id = @editionId
            LEFT JOIN item_analyses a ON a.item_id = i.id AND a.edition_id = @editionId
            WHERE i.published_at >= @since AND i.context_only = 0
              AND (i.rule_verdict = 'ad' OR a.verdict IN ('ad', 'skip')
                   OR EXISTS (SELECT 1 FROM edition_roles r WHERE r.item_id = i.id AND r.role IN ('duplicate', 'dropped', 'cut')))
            ORDER BY i.published_at DESC, i.id DESC
            LIMIT @limit
            """,
            new { editionId, since = Time.ToMs(since), limit }, cancellationToken: ct));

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

    /// <summary>
    /// Posts an issue took but did not turn into notes, with what happened to them in that issue: ads, posts the model
    /// skipped, repeats and posts below the cut. Newest first. Context-only ancestors are left out.
    /// </summary>
    public async Task<IReadOnlyList<FilteredItem>> ListLeftOutAsync(long issueId, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<FilteredRow>(new CommandDefinition(
            """
            SELECT i.id, s.name AS source_name, i.published_at, i.url, i.title, substr(i.text, 1, 600) AS text,
                   i.rule_verdict, i.rule_reason, NULL AS analysis_verdict, ii.role
            FROM issue_items ii
            JOIN items i ON i.id = ii.item_id
            JOIN sources s ON s.id = i.source_id
            WHERE ii.issue_id = @issueId AND i.context_only = 0 AND ii.role NOT IN ('note', 'context')
            ORDER BY i.published_at DESC, i.id DESC
            LIMIT @limit
            """,
            new { issueId, limit }, cancellationToken: ct));

        var result = new List<FilteredItem>();
        foreach (var r in rows)
        {
            if (FilteredItem.FromRole(r.role) is not { } outcome)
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
    }
#pragma warning restore IDE1006
}

/// <summary>Stored analyses of posts, by post and hash, for reuse within a run.</summary>
public sealed class AnalysisCache
{
    private readonly Dictionary<(long ItemId, string Hash), string> _json = [];
    private readonly HashSet<(long ItemId, string EditionId, string Hash)> _stored = [];

    /// <summary>Remembers an analysis an edition stored.</summary>
    public void Add(long itemId, string editionId, string hash, string json)
    {
        _json[(itemId, hash)] = json;
        _stored.Add((itemId, editionId, hash));
    }

    /// <summary>The stored analysis JSON of the post for the hash, or <c>null</c>.</summary>
    public string? Find(long itemId, string hash) => _json.GetValueOrDefault((itemId, hash));

    /// <summary>Whether the edition has this analysis stored already.</summary>
    public bool IsStoredFor(long itemId, string editionId, string hash) => _stored.Contains((itemId, editionId, hash));
}
