using System.Globalization;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Scheduling;

/// <summary>
/// Turns schedule rules (days of the week and a local time) into moments. Daylight saving time: a time that does
/// not exist on the day (the clock jumps over it) moves forward by the jump; a time that happens twice runs once,
/// at its first occurrence.
/// </summary>
public static class ScheduleCalendar
{
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"];

    /// <summary>Reads <c>7:00</c>, <c>07:00</c> or <c>07:00:00</c>.</summary>
    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>The stored form, <c>HH:mm</c>.</summary>
    public static string FormatTime(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>All moments in <c>(after, until]</c>, in order.</summary>
    public static IReadOnlyList<DateTimeOffset> Occurrences(
        IEnumerable<ScheduleRule> rules, DateTimeOffset after, DateTimeOffset until, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(zone);
        var parsed = Parse(rules);
        if (parsed.Count == 0 || until <= after)
            return [];

        // Local dates around the interval; a day either side covers any offset and DST shift.
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime).AddDays(-1);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(until, zone).DateTime).AddDays(1);
        var result = new SortedSet<DateTimeOffset>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            foreach (var (days, time) in parsed)
            {
                if (!days.Contains(day.DayOfWeek))
                    continue;
                var moment = ToMoment(day, time, zone);
                if (moment > after && moment <= until)
                    result.Add(moment);
            }
        }

        return [.. result];
    }

    /// <summary>The latest moment in <c>(after, until]</c>, or <c>null</c>.</summary>
    public static DateTimeOffset? Latest(IEnumerable<ScheduleRule> rules, DateTimeOffset after, DateTimeOffset until, TimeZoneInfo zone)
    {
        var all = Occurrences(rules, after, until, zone);
        return all.Count == 0 ? null : all[^1];
    }

    /// <summary>The first moment after <paramref name="after"/>, or <c>null</c> when the rules never fire.</summary>
    public static DateTimeOffset? Next(IEnumerable<ScheduleRule> rules, DateTimeOffset after, TimeZoneInfo zone)
    {
        var all = Occurrences(rules, after, after.AddDays(8), zone);
        return all.Count == 0 ? null : all[0];
    }

    /// <summary>The moment of a local date and time in the zone.</summary>
    internal static DateTimeOffset ToMoment(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            // Spring forward: 02:30 that does not exist becomes 03:30.
            var shift = zone.GetAdjustmentRules()
                .Where(r => r.DateStart <= local && r.DateEnd >= local)
                .Select(r => r.DaylightDelta)
                .FirstOrDefault(d => d > TimeSpan.Zero);
            local = local.Add(shift > TimeSpan.Zero ? shift : TimeSpan.FromHours(1));
            while (zone.IsInvalidTime(local))
                local = local.AddMinutes(30);
        }

        // Fall back: the first of the two moments, which has the larger offset.
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private static List<(HashSet<DayOfWeek> Days, TimeOnly Time)> Parse(IEnumerable<ScheduleRule> rules)
    {
        var result = new List<(HashSet<DayOfWeek>, TimeOnly)>();
        foreach (var rule in rules)
        {
            if (rule?.Days is { Count: > 0 } && TryParseTime(rule.Time, out var time))
                result.Add((rule.Days.ToHashSet(), time));
        }

        return result;
    }
}
