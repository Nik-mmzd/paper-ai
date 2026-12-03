namespace PaperAi.Core.Pipeline;

/// <summary>
/// A period cut into days counted back from its end: day 0 is the last 24 hours, and the earliest day may be shorter.
/// Shares limits out between the days.
/// </summary>
public sealed class PeriodDays
{
    /// <summary>Cuts <c>[from, to]</c> into days.</summary>
    public PeriodDays(DateTimeOffset from, DateTimeOffset to)
    {
        To = to;
        Count = DayCount(from, to);
    }

    /// <summary>End of the period.</summary>
    public DateTimeOffset To { get; }

    /// <summary>Number of days, at least 1.</summary>
    public int Count { get; }

    /// <summary>Day of a moment: 0 for the last 24 hours; moments outside the period go to the nearest day.</summary>
    public int IndexOf(DateTimeOffset moment) => Math.Clamp((int)Math.Floor((To - moment).TotalDays), 0, Count - 1);

    /// <summary>
    /// The items day by day in turns, the latest day first, each day in the given order: the first item of every
    /// day, then the second, and so on. Taking the first N of the result gives every day an equal share, and the
    /// share a quiet day leaves unused goes to the others.
    /// </summary>
    public IEnumerable<T> Spread<T>(IEnumerable<T> items, Func<T, DateTimeOffset> time, Func<IEnumerable<T>, IEnumerable<T>> order)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(order);
        var days = items.GroupBy(i => IndexOf(time(i))).OrderBy(g => g.Key).Select(g => order(g).ToList()).ToList();
        for (var turn = 0; days.Count > 0; turn++)
        {
            days.RemoveAll(d => d.Count <= turn);
            foreach (var day in days)
                yield return day[turn];
        }
    }

    /// <summary>The multiplier of the limits for a period: half its days, at least 1 (a week gives 3.5).</summary>
    public static double DefaultMultiplier(DateTimeOffset from, DateTimeOffset to) => Math.Max(1, DayCount(from, to) / 2.0);

    /// <summary>A limit times the multiplier, rounded up; 0 ("no limit") stays 0.</summary>
    public static int Scale(int limit, double multiplier) =>
        limit <= 0 ? limit : (int)Math.Min(int.MaxValue, Math.Ceiling(limit * multiplier));

    private static int DayCount(DateTimeOffset from, DateTimeOffset to) => Math.Max(1, (int)Math.Ceiling((to - from).TotalDays));
}
