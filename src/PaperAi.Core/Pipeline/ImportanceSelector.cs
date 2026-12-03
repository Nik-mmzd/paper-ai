namespace PaperAi.Core.Pipeline;

/// <summary>
/// Issue limits applied after the per-post model step, when importance is known: the most important news go on,
/// then the freshest among equally important ones. The rest is cut and does not wait for the next issue. With the
/// days of a period, every day gets its share, filled with the most important news of that day.
/// </summary>
public static class ImportanceSelector
{
    /// <summary>Keeps at most <paramref name="maxPerSource"/> stories of each source; 0 keeps all.</summary>
    /// <returns>Kept and cut stories, each in the input order.</returns>
    public static (List<AnalyzedStory> Kept, List<AnalyzedStory> Cut) PerSource(
        IReadOnlyList<AnalyzedStory> stories, int maxPerSource, PeriodDays? days = null)
    {
        ArgumentNullException.ThrowIfNull(stories);
        if (maxPerSource <= 0)
            return (stories.ToList(), []);

        var keep = stories
            .GroupBy(s => s.Story.Anchor.SourceId)
            .SelectMany(g => Pick(g, days, s => s.Story.Anchor.PublishedAt, Rank).Take(maxPerSource))
            .ToHashSet();
        return (stories.Where(keep.Contains).ToList(), stories.Where(s => !keep.Contains(s)).ToList());
    }

    /// <summary>
    /// Keeps at most <paramref name="max"/> news; a group of repeats is one news as important as its main story.
    /// 0 keeps all.
    /// </summary>
    /// <returns>Kept and cut groups, each in the input order.</returns>
    public static (List<DuplicateGroup> Kept, List<DuplicateGroup> Cut) PerIssue(
        IReadOnlyList<DuplicateGroup> groups, int max, PeriodDays? days = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (max <= 0 || groups.Count <= max)
            return (groups.ToList(), []);

        var keep = Pick(groups, days, g => g.Main.Story.Anchor.PublishedAt, Rank).Take(max).ToHashSet();
        return (groups.Where(keep.Contains).ToList(), groups.Where(g => !keep.Contains(g)).ToList());
    }

    private static IEnumerable<T> Pick<T>(
        IEnumerable<T> items, PeriodDays? days, Func<T, DateTimeOffset> time, Func<IEnumerable<T>, IEnumerable<T>> rank) =>
        days is null ? rank(items) : days.Spread(items, time, rank);

    private static IEnumerable<AnalyzedStory> Rank(IEnumerable<AnalyzedStory> stories) =>
        stories
            .OrderByDescending(s => s.Analysis.Importance)
            .ThenByDescending(s => s.Story.Anchor.PublishedAt)
            .ThenBy(s => s.Story.Anchor.Id);

    private static IEnumerable<DuplicateGroup> Rank(IEnumerable<DuplicateGroup> groups) =>
        groups
            .OrderByDescending(g => g.Main.Analysis.Importance)
            .ThenByDescending(g => g.Main.Story.Anchor.PublishedAt)
            .ThenBy(g => g.Main.Story.Anchor.Id);
}
