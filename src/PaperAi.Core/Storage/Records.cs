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
    /// <summary>Ids of the editions that read the source.</summary>
    public IReadOnlyList<string> Editions { get; init; } = [];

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

    /// <summary>The best available text: the downloaded article if any, otherwise the post text.</summary>
    public string BestText => FullTextStatus == FullTextStatuses.Ok && !string.IsNullOrWhiteSpace(FullText) ? FullText : Text;
}

/// <summary>Values of <c>items.full_text_status</c>.</summary>
public static class FullTextStatuses
{
    public const string Ok = "ok";
    public const string Failed = "failed";

    /// <summary>The site answered with an anti-bot check page instead of the article.</summary>
    public const string Blocked = "blocked";
}

/// <summary>How article downloads of one source went.</summary>
/// <param name="Ok">Articles extracted.</param>
/// <param name="Failed">Pages without a readable article.</param>
/// <param name="Blocked">Pages hidden behind an anti-bot check.</param>
public sealed record FullTextStats(int Ok, int Failed, int Blocked);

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

    /// <summary>Over the issue limits after the model step: less important than what went in.</summary>
    public const string Cut = "cut";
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
    string EditionId,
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
    bool CostComplete = true,
    long? IssueNumber = null);

/// <summary>An issue without its data, for lists. <c>Number</c> counts within the edition; <c>Id</c> among all issues.</summary>
public sealed record IssueSummary(
    long Id,
    string EditionId,
    long Number,
    DateTimeOffset CreatedAt,
    DateTimeOffset PeriodFrom,
    DateTimeOffset PeriodTo,
    RunMode Mode,
    RunTrigger Trigger,
    string Language,
    string? PdfPath,
    string? MarkdownPath,
    PaperAi.Core.Llm.UsageTotals? Usage = null);

/// <summary>Why a post did not become a note.</summary>
public enum FilterOutcome
{
    /// <summary>The free rules marked it as an ad.</summary>
    AdByRule,
    /// <summary>The model marked it as an ad.</summary>
    AdByModel,
    /// <summary>The model found it not worth an issue.</summary>
    SkippedByModel,
    /// <summary>Another post of the same run tells the same news.</summary>
    Duplicate,
    /// <summary>The news was already published in a recent issue.</summary>
    AlreadyPublished,
    /// <summary>Over the issue limits: less important than the news that went in.</summary>
    BelowTheCut,
}

/// <summary>A post that did not become a note, for the "Left out" list of the issues screen.</summary>
/// <param name="ItemId">Post id.</param>
/// <param name="SourceName">Name of the source.</param>
/// <param name="PublishedAt">When the post was published.</param>
/// <param name="Url">Address of the post or article.</param>
/// <param name="Title">Title, if the source gives one.</param>
/// <param name="TextStart">Beginning of the text.</param>
/// <param name="Outcome">What happened to it.</param>
/// <param name="RuleReason">For <see cref="FilterOutcome.AdByRule"/>, the stored reason (see <c>Rules.RuleReason</c>).</param>
public sealed record FilteredItem(
    long ItemId,
    string SourceName,
    DateTimeOffset PublishedAt,
    string? Url,
    string? Title,
    string TextStart,
    FilterOutcome Outcome,
    string? RuleReason)
{
    /// <summary>
    /// Decides the outcome from the stored verdicts. The current rule verdict wins; then the role in the latest
    /// issue that took the post; then the model verdict. <c>null</c> means the post was published or is still queued.
    /// </summary>
    public static FilterOutcome? Classify(string? ruleVerdict, string? latestRole, string? analysisVerdict)
    {
        if (ruleVerdict == Rules.RuleVerdict.AdValue)
            return FilterOutcome.AdByRule;
        if (latestRole is IssueItemRoles.Note or IssueItemRoles.Context)
            return null;
        if (FromRole(latestRole) is { } byRole)
            return byRole;

        return analysisVerdict switch
        {
            Pipeline.Verdicts.Ad => FilterOutcome.AdByModel,
            Pipeline.Verdicts.Skip => FilterOutcome.SkippedByModel,
            _ => null,
        };
    }

    /// <summary>What a role in an issue says about the post; <c>null</c> for notes, context and unknown roles.</summary>
    public static FilterOutcome? FromRole(string? role) => role switch
    {
        IssueItemRoles.AdByRule => FilterOutcome.AdByRule,
        IssueItemRoles.AdByModel => FilterOutcome.AdByModel,
        IssueItemRoles.Skip => FilterOutcome.SkippedByModel,
        IssueItemRoles.Duplicate => FilterOutcome.Duplicate,
        IssueItemRoles.Dropped => FilterOutcome.AlreadyPublished,
        IssueItemRoles.Cut => FilterOutcome.BelowTheCut,
        _ => null,
    };
}
