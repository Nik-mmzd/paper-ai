using System.Globalization;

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
}
