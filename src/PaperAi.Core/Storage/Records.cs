using PaperAi.Plugins;

namespace PaperAi.Core.Storage;

/// <summary>A configured source.</summary>
public sealed record SourceRecord(
    long Id,
    string PluginId,
    string Name,
    SettingsValues Settings,
    bool Enabled,
    string? Cursor,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastFetchAt,
    string? LastStatus,
    string? LastError,
    int? LastItemCount)
{
    /// <summary>The source as the plugin sees it.</summary>
    public SourceConfig ToConfig() => new(Id, Name, Settings);
}

/// <summary>A cached post.</summary>
public sealed record StoredItem
{
    public long Id { get; init; }
    public long SourceId { get; init; }
    public required string ExternalId { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
    public DateTimeOffset FetchedAt { get; init; }
    public string? Url { get; init; }
    public string? Title { get; init; }
    public required string Text { get; init; }
    public IReadOnlyList<string> Links { get; init; } = [];
    public string? ReplyToExternalId { get; init; }
    public bool ContextOnly { get; init; }
    public bool NeedsFullText { get; init; }
    public string? FullText { get; init; }
    public string? FullTextStatus { get; init; }
    public string? RuleVerdict { get; init; }
    public string? RuleReason { get; init; }
    public string? AnalysisHash { get; init; }
    public string? AnalysisVerdict { get; init; }
    public string? AnalysisJson { get; init; }

    /// <summary>The best available text: the downloaded article if any, otherwise the post text.</summary>
    public string BestText => FullTextStatus == FullTextStatuses.Ok && !string.IsNullOrWhiteSpace(FullText) ? FullText : Text;
}

/// <summary>Values of <c>items.full_text_status</c>.</summary>
public static class FullTextStatuses
{
    public const string Ok = "ok";
    public const string Failed = "failed";
}

/// <summary>Values of <c>issue_items.role</c>.</summary>
public static class IssueItemRoles
{
    public const string Note = "note";
    public const string Duplicate = "duplicate";
    public const string Dropped = "dropped";
    public const string AdByRule = "ad_rule";
    public const string AdByModel = "ad_model";
    public const string Skip = "skip";
    public const string Context = "context";
}

/// <summary>How a run was started.</summary>
public enum RunTrigger
{
    /// <summary>"Collect now" in the window.</summary>
    Manual,
    /// <summary>The built-in scheduler.</summary>
    Scheduled,
    /// <summary><c>PaperAi.exe --run</c>.</summary>
    CommandLine,
    /// <summary>The developer CLI.</summary>
    Cli,
}

/// <summary>Which posts a run takes.</summary>
public enum RunMode
{
    /// <summary>Posts newer than the last run, limited by the lookback.</summary>
    SinceLastRun,
    /// <summary>All posts of an explicit period, including already published ones.</summary>
    Period,
}

/// <summary>Final state of a run.</summary>
public enum RunStatus
{
    Running,
    Succeeded,
    /// <summary>The run finished but there was nothing to publish.</summary>
    Empty,
    Failed,
    Cancelled,
}

/// <summary>A row of the run log.</summary>
public sealed record RunRecord(
    long Id,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    RunTrigger Trigger,
    RunMode Mode,
    DateTimeOffset? PeriodFrom,
    DateTimeOffset? PeriodTo,
    RunStatus Status,
    string? Error,
    string CountersJson,
    long PromptTokens,
    long CompletionTokens,
    long? IssueId,
    decimal CostUsd = 0,
    bool CostComplete = true);

/// <summary>An issue without its data, for lists.</summary>
public sealed record IssueSummary(
    long Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset PeriodFrom,
    DateTimeOffset PeriodTo,
    RunMode Mode,
    RunTrigger Trigger,
    string Language,
    string? PdfPath,
    string? MarkdownPath,
    PaperAi.Core.Llm.UsageTotals? Usage = null);
