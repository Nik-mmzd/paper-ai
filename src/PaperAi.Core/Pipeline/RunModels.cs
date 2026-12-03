using System.Text.Json;
using PaperAi.Core.Issues;
using PaperAi.Core.Output;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Pipeline;

/// <summary>What to run.</summary>
/// <param name="Trigger">Who started the run.</param>
/// <param name="Mode">Since the last run, or an explicit period.</param>
/// <param name="From">Start of the period (period mode).</param>
/// <param name="To">End of the period (period mode); now when omitted.</param>
public sealed record RunOptions(RunTrigger Trigger, RunMode Mode = RunMode.SinceLastRun, DateTimeOffset? From = null, DateTimeOffset? To = null)
{
    /// <summary>The edition to make an issue of; <c>null</c> means the first one.</summary>
    public string? EditionId { get; init; }

    /// <summary>Overrides the per-run post limit (developer checks with a small budget).</summary>
    public int? MaxItemsPerRun { get; init; }

    /// <summary>Overrides the number of parallel model requests.</summary>
    public int? MaxParallelRequests { get; init; }

    /// <summary>Send the issue to the configured outputs (PDF, Markdown). Developer tools render it themselves.</summary>
    public bool WriteOutputs { get; init; } = true;

    /// <summary>Period mode: how the limits share out the period.</summary>
    public PeriodSelection Selection { get; init; } = PeriodSelection.EvenByDay;

    /// <summary>
    /// Period mode: multiplies the read and issue limits of the settings (0, "no limit", stays 0); <c>null</c> takes
    /// <see cref="PeriodDays.DefaultMultiplier"/>.
    /// </summary>
    public double? LimitMultiplier { get; init; }
}

/// <summary>How the limits share out a period.</summary>
public enum PeriodSelection
{
    /// <summary>
    /// Every day of the period gets its share of each limit: the freshest posts of the day are read, the most
    /// important ones of the day go into the issue.
    /// </summary>
    EvenByDay,

    /// <summary>
    /// One ranking for the whole period: the freshest posts are read (the read limit only caps the spending), the most
    /// important ones go into the issue.
    /// </summary>
    MostImportant,
}

/// <summary>Steps of a run, for progress display.</summary>
public enum RunStage
{
    Collecting,
    Filtering,
    FullText,
    Analyzing,
    Composing,
    Publishing,
}

/// <summary>Progress of a run.</summary>
/// <param name="Stage">Current step.</param>
/// <param name="Done">Finished units of the step.</param>
/// <param name="Total">All units of the step; 0 when unknown.</param>
/// <param name="Detail">Optional detail, for example the source being read.</param>
public sealed record RunProgress(RunStage Stage, int Done, int Total, string? Detail = null)
{
    /// <summary>Tokens and money spent so far.</summary>
    public Llm.UsageTotals? Usage { get; init; }
}

/// <summary>Adds the money spent so far to every progress report.</summary>
internal sealed class UsageReportingProgress(IProgress<RunProgress> inner, UsageMeter usage) : IProgress<RunProgress>
{
    public void Report(RunProgress value) => inner.Report(value with { Usage = usage.Snapshot() });
}

/// <summary>Counters of a run, stored in the run log.</summary>
public sealed class RunCounters
{
    public int Sources { get; set; }
    public int FailedSources { get; set; }
    public int Fetched { get; set; }
    public int NewItems { get; set; }
    public int Candidates { get; set; }
    public int SkippedByLimits { get; set; }
    public int Stories { get; set; }
    public int AdsByRules { get; set; }
    public int FullTextFetched { get; set; }
    public int FullTextFailed { get; set; }
    public int FullTextBlocked { get; set; }
    public int Analyzed { get; set; }
    public int AnalysisCached { get; set; }
    public int AdsByModel { get; set; }
    public int SkippedByModel { get; set; }
    public int Failed { get; set; }
    public int Duplicates { get; set; }
    public int Dropped { get; set; }
    public int CutByImportance { get; set; }
    public int Notes { get; set; }
    public int RubricsFailed { get; set; }
    public int Purged { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

/// <summary>Result of a run.</summary>
public sealed record RunOutcome(
    long RunId,
    RunStatus Status,
    long? IssueId,
    IssueData? Issue,
    RunCounters Counters,
    string? Error,
    IReadOnlyList<OutputResult> Outputs)
{
    /// <summary>The edition the run made an issue of; empty when the run could not start.</summary>
    public string EditionId { get; init; } = "";

    /// <summary>Name of that edition.</summary>
    public string EditionName { get; init; } = "";

    /// <summary>Number of the issue within the edition.</summary>
    public long? IssueNumber => Issue?.Number ?? IssueId;

    /// <summary>Tokens and money the run spent.</summary>
    public Llm.UsageTotals Usage { get; init; } = Llm.UsageTotals.Zero;

    /// <summary>A spending limit stopped the model step; the remaining posts stay queued.</summary>
    public bool StoppedByBudget { get; init; }
}
