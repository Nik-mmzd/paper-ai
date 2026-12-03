using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Pipeline;

/// <summary>
/// Limits of one run. A run since the last one takes them from the settings. A period multiplies the read and issue
/// limits and, when shared out evenly between several days, asks the sources for the whole period, so that every day
/// has posts to choose from.
/// </summary>
/// <param name="FetchPerSource">How many posts a source is asked for.</param>
/// <param name="ReadPerSource">Posts of one source the model reads.</param>
/// <param name="ReadPerRun">Posts of the run the model reads.</param>
/// <param name="IssuePerSource">News of one source in the issue; 0 — no limit.</param>
/// <param name="IssueNews">News in the issue; 0 — no limit.</param>
/// <param name="Days">Days the limits are shared out between; <c>null</c> — one ranking for the whole window.</param>
/// <param name="Multiplier">The multiplier applied (1 outside period mode).</param>
public sealed record RunLimits(
    int FetchPerSource, int ReadPerSource, int ReadPerRun, int IssuePerSource, int IssueNews, PeriodDays? Days, double Multiplier)
{
    /// <summary>Limits for <paramref name="options"/> over <c>[from, to]</c>.</summary>
    public static RunLimits For(RunOptions options, CollectionSettings collection, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(collection);
        if (options.Mode != RunMode.Period)
        {
            return new RunLimits(collection.MaxItemsPerSource, collection.MaxItemsPerSource,
                options.MaxItemsPerRun ?? collection.MaxItemsPerRun, collection.IssueMaxPerSource, collection.IssueMaxNews, null, 1);
        }

        var multiplier = options.LimitMultiplier is { } m && double.IsFinite(m) && m > 0 ? m : PeriodDays.DefaultMultiplier(from, to);
        var days = new PeriodDays(from, to);

        // A single day needs no sharing out, and the freshest posts of a source are all it reads.
        var even = options.Selection == PeriodSelection.EvenByDay && days.Count > 1;
        var readPerSource = PeriodDays.Scale(collection.MaxItemsPerSource, multiplier);
        return new RunLimits(
            even ? Math.Max(PeriodFetchLimit, readPerSource) : readPerSource,
            readPerSource,

            // An explicit per-run cap (developer checks) is taken as it is.
            options.MaxItemsPerRun ?? PeriodDays.Scale(collection.MaxItemsPerRun, multiplier),
            PeriodDays.Scale(collection.IssueMaxPerSource, multiplier),
            PeriodDays.Scale(collection.IssueMaxNews, multiplier),
            even ? days : null,
            multiplier);
    }

    /// <summary>
    /// How many posts a source is asked for when a period is shared out by day: everything of the period in practice,
    /// but a finite number, so that a plugin which sizes a list or an API request by it does not fail.
    /// </summary>
    public const int PeriodFetchLimit = 10_000;
}
