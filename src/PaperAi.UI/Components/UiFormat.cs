using System.Globalization;
using Microsoft.Extensions.Localization;
using PaperAi.Core.Llm;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Components;

/// <summary>Date and number formatting in the interface language and the local time zone.</summary>
public sealed class UiFormat(UiLanguage language, TimeProvider time)
{
    private CultureInfo Culture => language.FormatCulture;

    /// <summary>Converts to local time.</summary>
    public DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, time.LocalTimeZone);

    /// <summary>Date and time, for example "3 Dec 2026, 13:17".</summary>
    public string DateTime(DateTimeOffset value)
    {
        var local = Local(value);
        return local.ToString("d MMM yyyy", Culture) + ", " + local.ToString("t", Culture);
    }

    /// <summary>Day of the week, date and time, for example "Thu, 4 December, 07:00".</summary>
    public string WeekdayDateTime(DateTimeOffset value)
    {
        var local = Local(value);
        return local.ToString("ddd, d MMMM", Culture) + ", " + local.ToString("t", Culture);
    }

    /// <summary>A period: the date is shown once when both ends fall on the same day.</summary>
    public string Period(DateTimeOffset from, DateTimeOffset to)
    {
        var a = Local(from);
        var b = Local(to);
        return a.Date == b.Date
            ? $"{a.ToString("d MMM yyyy", Culture)}, {a.ToString("t", Culture)} – {b.ToString("t", Culture)}"
            : $"{DateTime(from)} – {DateTime(to)}";
    }

    /// <summary>Seconds with one decimal.</summary>
    public string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.0", Culture);

    /// <summary>A whole number with group separators.</summary>
    public string Integer(long value) => value.ToString("N0", Culture);

    /// <summary>US dollars with as many decimals as small amounts need: $12.40, $0.10, $0.143, $0.0021.</summary>
    public string Money(decimal usd) => "$" + (usd == 0 ? "0"
        : usd >= 0.01m ? usd.ToString(usd >= 1 ? "0.00" : "0.00##", Culture)
        : usd.ToString("0.######", Culture));

    /// <summary>
    /// "Tokens: 12 345 · ≈ $0.014"; "free" for free models, "at least …" when some prices are unknown,
    /// tokens only when no price is known. Empty when nothing was spent.
    /// </summary>
    public string Usage(IStringLocalizer<Strings> l, UsageTotals? usage)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (usage is null || usage.Tokens == 0)
            return "";
        var tokens = l["Usage_Tokens", Integer(usage.Tokens)].Value;
        string? cost = usage.CostComplete
            ? usage.CostUsd == 0 ? l["Usage_Free"].Value : l["Usage_Approx", Money(usage.CostUsd)].Value
            : usage.CostUsd > 0 ? l["Usage_AtLeast", Money(usage.CostUsd)].Value : null;
        return cost is null ? tokens : tokens + " · " + cost;
    }
}
