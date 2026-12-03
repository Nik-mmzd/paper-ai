using System.Globalization;
using System.Text.RegularExpressions;

namespace PaperAi.Sources.Rss;

/// <summary>
/// Parses the date formats found in real feeds: RFC 822/2822 with numeric or named time zones
/// (and the usual deviations from it), ISO 8601 / RFC 3339, and the JavaScript <c>Date</c> string.
/// A date without a time zone is taken as UTC.
/// </summary>
internal static partial class FeedDates
{
    private static readonly Dictionary<string, int> ZoneHours = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UT"] = 0, ["UTC"] = 0, ["GMT"] = 0, ["Z"] = 0, ["WET"] = 0,
        ["EST"] = -5, ["EDT"] = -4, ["CST"] = -6, ["CDT"] = -5,
        ["MST"] = -7, ["MDT"] = -6, ["PST"] = -8, ["PDT"] = -7,
        ["AKST"] = -9, ["AKDT"] = -8, ["HST"] = -10,
        ["BST"] = 1, ["WEST"] = 1, ["CET"] = 1, ["MEZ"] = 1, ["CEST"] = 2, ["MESZ"] = 2,
        ["EET"] = 2, ["EEST"] = 3, ["MSK"] = 3, ["MSD"] = 4,
        ["JST"] = 9, ["KST"] = 9, ["AEST"] = 10, ["AEDT"] = 11, ["NZST"] = 12, ["NZDT"] = 13,
    };

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>Returns the moment in UTC, or <c>null</c> when the text is not a recognizable date.</summary>
    public static DateTimeOffset? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var s = WhitespaceRegex().Replace(value.Trim(), " ");
        return ParseIso(s) ?? ParseRfc822(s) ?? ParseMonthFirst(s) ?? ParseAnything(s);
    }

    private static DateTimeOffset? ParseIso(string s)
    {
        var m = IsoRegex().Match(s);
        if (!m.Success)
            return null;

        var offset = ParseZone(m.Groups["zone"].Value);
        if (offset is null)
            return null;

        var fraction = m.Groups["fraction"].Success ? m.Groups["fraction"].Value : "";
        var ticks = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(7, '0')[..7], CultureInfo.InvariantCulture);

        return Create(
            Int(m, "year"), Int(m, "month"), Int(m, "day"),
            Int(m, "hour"), Int(m, "minute"), Int(m, "second"),
            offset.Value, ticks);
    }

    private static DateTimeOffset? ParseRfc822(string s)
    {
        var m = Rfc822Regex().Match(s);
        return m.Success ? FromNamedMonth(m) : null;
    }

    private static DateTimeOffset? ParseMonthFirst(string s)
    {
        var m = MonthFirstRegex().Match(s);
        return m.Success ? FromNamedMonth(m) : null;
    }

    private static DateTimeOffset? FromNamedMonth(Match m)
    {
        var month = MonthNumber(m.Groups["month"].Value);
        var offset = ParseZone(m.Groups["zone"].Value);
        if (month == 0 || offset is null)
            return null;

        var year = Int(m, "year");
        if (m.Groups["year"].Value.Length <= 2)
            year += year < 50 ? 2000 : 1900;
        else if (year < 1000)
            year += 1900;

        return Create(year, month, Int(m, "day"), Int(m, "hour"), Int(m, "minute"), Int(m, "second"), offset.Value, 0);
    }

    /// <summary>Last resort for formats the patterns above do not cover.</summary>
    private static DateTimeOffset? ParseAnything(string s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var result)
            ? result.ToUniversalTime()
            : null;

    /// <summary>Parses a zone: empty (UTC), <c>+0300</c>, <c>-05:00</c>, <c>GMT+3</c>, or a name such as <c>EST</c>.</summary>
    private static TimeSpan? ParseZone(string zone)
    {
        var z = ZoneCommentRegex().Replace(zone, "").Trim();
        if (z.Length == 0)
            return TimeSpan.Zero;

        var numeric = NumericZoneRegex().Match(z);
        if (numeric.Success)
        {
            var hours = Int(numeric, "hours");
            var minutes = numeric.Groups["minutes"].Success ? Int(numeric, "minutes") : 0;
            if (hours > 14 || minutes > 59)
                return null;

            var offset = new TimeSpan(hours, minutes, 0);
            return numeric.Groups["sign"].Value == "-" ? -offset : offset;
        }

        if (!NamedZoneRegex().IsMatch(z))
            return null;

        // Unknown names, including single-letter military zones, are treated as UTC (RFC 2822, 4.3).
        return TimeSpan.FromHours(ZoneHours.GetValueOrDefault(z));
    }

    private static int MonthNumber(string name)
    {
        if (name.Length < 3)
            return 0;

        var index = Array.IndexOf(Months, name[..3].ToLowerInvariant());
        return index + 1;
    }

    private static DateTimeOffset? Create(int year, int month, int day, int hour, int minute, int second, TimeSpan offset, int ticks)
    {
        try
        {
            return new DateTimeOffset(year, month, day, hour, minute, second, offset).AddTicks(ticks).ToUniversalTime();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int Int(Match m, string group) =>
        m.Groups[group].Success && m.Groups[group].Value.Length > 0
            ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture)
            : 0;

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(
        @"^(?<year>\d{4})-(?<month>\d{1,2})-(?<day>\d{1,2})(?:[Tt ](?<hour>\d{1,2}):(?<minute>\d{2})(?::(?<second>\d{2})(?:[.,](?<fraction>\d+))?)?)?\s*(?<zone>[Zz]|(?:UTC|GMT)?\s*[+-]\d{1,2}(?::?\d{2})?|[A-Za-z]{1,5})?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex IsoRegex();

    [GeneratedRegex(
        @"^(?:[A-Za-z]{2,9}\.?,?\s*)?(?<day>\d{1,2})[\s-]+(?<month>[A-Za-z]{3,9})\.?[\s-]+(?<year>\d{2,4}),?\s+(?<hour>\d{1,2}):(?<minute>\d{2})(?::(?<second>\d{2}))?(?:[.,]\d+)?\s*(?<zone>.*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Rfc822Regex();

    [GeneratedRegex(
        @"^(?:[A-Za-z]{2,9}\.?,?\s+)?(?<month>[A-Za-z]{3,9})\.?\s+(?<day>\d{1,2}),?\s+(?<year>\d{4}),?\s+(?<hour>\d{1,2}):(?<minute>\d{2})(?::(?<second>\d{2}))?(?:[.,]\d+)?\s*(?<zone>.*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MonthFirstRegex();

    [GeneratedRegex(@"\s*\([^)]*\)\s*$")]
    private static partial Regex ZoneCommentRegex();

    [GeneratedRegex(@"^(?:(?:UTC|GMT|UT)\s*)?(?<sign>[+-])(?<hours>\d{1,2})(?::?(?<minutes>\d{2}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumericZoneRegex();

    [GeneratedRegex(@"^[A-Za-z]{1,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamedZoneRegex();
}
