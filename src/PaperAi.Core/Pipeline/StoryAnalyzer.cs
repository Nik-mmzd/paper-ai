using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Llm;
using PaperAi.Core.Text;

namespace PaperAi.Core.Pipeline;

/// <summary>Model verdicts.</summary>
public static class Verdicts
{
    public const string Keep = "keep";
    public const string Ad = "ad";
    public const string Skip = "skip";
}

/// <summary>Result of the per-post model step.</summary>
public sealed record Analysis(string Verdict, string Rubric, string Title, string Summary, int Importance)
{
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static Analysis? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<Analysis>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

/// <summary>Outcome of analysing one story.</summary>
/// <param name="Analysis">The result, or <c>null</c> when the model failed twice.</param>
/// <param name="Hash">Hash of the prompt and input; the cache key.</param>
/// <param name="FromCache">The result was reused from an earlier run.</param>
/// <param name="Error">Why the analysis failed.</param>
public sealed record AnalysisOutcome(Analysis? Analysis, string Hash, bool FromCache, string? Error);

/// <summary>Per-story triage and summary with the cheap model.</summary>
public sealed class StoryAnalyzer(
    ILlmClient client,
    string editorial,
    string language,
    IReadOnlyList<string> rubrics,
    int maxTextChars,
    UsageMeter usage,
    ILogger logger)
{
    private readonly string _system = Prompts.AnalysisSystem(editorial, language, rubrics);
    private readonly string _schema = Prompts.AnalysisSchema(rubrics);

    /// <summary>The user message for a story.</summary>
    public string BuildUserMessage(Story story, string sourceName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Source: {sourceName}");
        sb.AppendLine($"Published: {story.Anchor.PublishedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC");
        if (story.Anchor.Url is not null)
            sb.AppendLine($"Address: {story.Anchor.Url}");

        var otherBudget = Math.Max(300, maxTextChars / 3);
        foreach (var item in story.Items)
        {
            sb.AppendLine();
            var isContext = story.ContextIds.Contains(item.Id);
            var label = isContext ? "[Earlier post, context only]" : item.Id == story.Anchor.Id ? "[Post]" : "[Reply]";
            sb.AppendLine(label);
            if (!string.IsNullOrWhiteSpace(item.Title))
                sb.AppendLine($"Title: {item.Title}");
            var text = TextTools.NormalizeWhitespace(item.BestText);
            sb.AppendLine(TextTools.Truncate(text, item.Id == story.Anchor.Id ? maxTextChars : otherBudget));
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Cache key of the analysis: changes when the model, the prompt, the rubrics or the post changes. With the model
    /// in the key, switching to another model analyses the posts again instead of reusing answers of the old one.
    /// </summary>
    public string ComputeHash(string userMessage) =>
        TextTools.Sha256(client.Model + "\n\u001e\n" + _system + "\n\u001e\n" + userMessage);

    /// <summary>
    /// Analyses a story, reusing a stored result with the same hash (made by any edition). Retries once on an
    /// unreadable answer.
    /// </summary>
    public async Task<AnalysisOutcome> AnalyzeAsync(Story story, string sourceName, Storage.AnalysisCache? cache, CancellationToken ct)
    {
        var user = BuildUserMessage(story, sourceName);
        var hash = ComputeHash(user);
        if (cache?.Find(story.Anchor.Id, hash) is { } json && Analysis.FromJson(json) is { } cached)
            return new AnalysisOutcome(cached, hash, true, null);

        string? error = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var response = await client.CompleteAsync(
                new LlmRequest(_system, user, "post_analysis", _schema), ct);
            usage.Add(response);
            var analysis = Parse(response.Content, story);
            if (analysis is not null)
                return new AnalysisOutcome(analysis, hash, false, null);

            error = "unreadable answer";
            logger.LogWarning("Unreadable analysis answer for item {ItemId} (attempt {Attempt}): {Answer}",
                story.Anchor.Id, attempt, TextTools.Truncate(response.Content, 300));
        }

        return new AnalysisOutcome(null, hash, false, error);
    }

    /// <summary>Validates and normalizes the model answer; <c>null</c> when it is unusable.</summary>
    internal Analysis? Parse(string content, Story story)
    {
        var obj = JsonAnswer.TryParseObject(content);
        if (obj is null)
            return null;

        var verdict = NormalizeVerdict(JsonAnswer.GetString(obj, "verdict"));
        if (verdict is null)
            return null;

        var rubric = MatchRubric(JsonAnswer.GetString(obj, "rubric"), rubrics);
        var title = JsonAnswer.GetString(obj, "title");
        var summary = JsonAnswer.GetString(obj, "summary");
        var importance = Math.Clamp(JsonAnswer.GetInt(obj, "importance") ?? 3, 1, 5);

        if (verdict == Verdicts.Keep && (summary is null || (title is null && story.Anchor.Title is null)))
            return null;

        return new Analysis(verdict, rubric, title ?? story.Anchor.Title ?? "", summary ?? "", importance);
    }

    internal static string? NormalizeVerdict(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "keep" or "include" or "yes" or "news" => Verdicts.Keep,
        "ad" or "ads" or "advert" or "advertising" or "advertisement" or "sponsored" or "promo" => Verdicts.Ad,
        "skip" or "drop" or "exclude" or "no" or "reject" => Verdicts.Skip,
        _ => null,
    };

    /// <summary>Maps the model's rubric to the configured list; unknown values go to the last (catch-all) rubric.</summary>
    internal static string MatchRubric(string? value, IReadOnlyList<string> rubrics)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var exact = rubrics.FirstOrDefault(r => string.Equals(r, value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact;

            var normalized = TextTools.NormalizeForComparison(value);
            var close = rubrics.FirstOrDefault(r => TextTools.NormalizeForComparison(r) == normalized)
                        ?? rubrics.FirstOrDefault(r =>
                        {
                            var n = TextTools.NormalizeForComparison(r);
                            return n.Length > 0 && normalized.Length > 0 && (n.Contains(normalized) || normalized.Contains(n));
                        });
            if (close is not null)
                return close;
        }

        return rubrics[^1];
    }
}

/// <summary>Counts tokens and money across parallel model calls.</summary>
public sealed class UsageMeter
{
    private readonly Lock _lock = new();
    private long _prompt;
    private long _completion;
    private decimal _cost;
    private bool _costUnknown;

    public long PromptTokens { get { lock (_lock) return _prompt; } }
    public long CompletionTokens { get { lock (_lock) return _completion; } }

    /// <summary>Known cost so far, US dollars.</summary>
    public decimal CostUsd { get { lock (_lock) return _cost; } }

    /// <summary>The cost of every request so far is known.</summary>
    public bool CostComplete { get { lock (_lock) return !_costUnknown; } }

    public void Add(LlmResponse response)
    {
        lock (_lock)
        {
            _prompt += response.PromptTokens;
            _completion += response.CompletionTokens;
            if (response.Cost is { } cost)
                _cost += cost;
            else
                _costUnknown = true;
        }
    }

    /// <summary>A spending limit stopped the model step.</summary>
    public bool BudgetExceeded { get; set; }

    /// <summary>A consistent snapshot.</summary>
    public UsageTotals Snapshot()
    {
        lock (_lock)
            return new UsageTotals(_prompt, _completion, _cost, !_costUnknown);
    }
}
