using System.Globalization;

namespace PaperAi.Core.Issues;

/// <summary>
/// Fixed words of a printed issue (section names, the stats line) and date formatting in the issue language.
/// Russian, Ukrainian and English are built in; any other language falls back to English.
/// </summary>
public sealed class IssueLabels
{
    private const char Nbsp = ' ';

    private readonly TimeZoneInfo _timeZone;
    private readonly bool _cyrillic;

    private IssueLabels(string language, TimeZoneInfo timeZone)
    {
        Language = language is "ru" or "uk" ? language : "en";
        _cyrillic = Language != "en"; // Day-month order, 24-hour time and "№", shared by the Cyrillic languages.
        Culture = CultureInfo.GetCultureInfo(Language);
        _timeZone = timeZone;

        if (Language == "uk")
        {
            Lead = "Головне";
            Sources = "Джерела";
            Source = "Джерело";
            Period = "За період";
            Contents = "У номері";
            Stats = "Про випуск";
            Empty = "За цей період новин немає.";
            GeneratedBy = "Підготовлено в Paper AI";
            Editor = "Головний редактор";
            Triage = "Відбір новин";
            StatCollected = "зібрано";
            StatFilteredByRules = "відсіяно правилами";
            StatAdsByModel = "реклама";
            StatSkippedByModel = "нецікаво";
            StatDuplicates = "повтори";
            StatSkippedByLimits = "понад ліміти";
            StatFailed = "не оброблено";
            StatFailedSources = "недоступних джерел";
            StatNotes = "нотаток";
            IssueWord = "Випуск";
        }
        else if (_cyrillic)
        {
            IssueWord = "Выпуск";
            Lead = "Главное";
            Sources = "Источники";
            Source = "Источник";
            Period = "За период";
            Contents = "В номере";
            Stats = "О выпуске";
            Empty = "За этот период новостей нет.";
            GeneratedBy = "Подготовлено в Paper AI";
            Editor = "Главный редактор";
            Triage = "Отбор новостей";
            StatCollected = "собрано";
            StatFilteredByRules = "отсеяно правилами";
            StatAdsByModel = "реклама";
            StatSkippedByModel = "неинтересно";
            StatDuplicates = "повторы";
            StatSkippedByLimits = "сверх лимитов";
            StatFailed = "не обработано";
            StatFailedSources = "недоступных источников";
            StatNotes = "заметок";
        }
        else
        {
            Lead = "Top story";
            Sources = "Sources";
            Source = "Source";
            Period = "Covering";
            Contents = "In this issue";
            Stats = "About this issue";
            Empty = "No news for this period.";
            GeneratedBy = "Made with Paper AI";
            Editor = "Editor-in-chief";
            Triage = "News selection";
            StatCollected = "collected";
            StatFilteredByRules = "filtered by rules";
            StatAdsByModel = "ads";
            StatSkippedByModel = "not interesting";
            StatDuplicates = "repeats";
            StatSkippedByLimits = "over limits";
            StatFailed = "not processed";
            StatFailedSources = "unavailable sources";
            StatNotes = "notes";
            IssueWord = "Issue No.";
        }
    }

    /// <summary>Word before the issue number.</summary>
    private string IssueWord { get; }

    /// <summary>Language of the labels: <c>ru</c>, <c>uk</c> or <c>en</c>.</summary>
    public string Language { get; }

    /// <summary>Culture used for dates and numbers.</summary>
    public CultureInfo Culture { get; }

    /// <summary>Heading of the main story.</summary>
    public string Lead { get; }

    /// <summary>"Sources".</summary>
    public string Sources { get; }

    /// <summary>"Source".</summary>
    public string Source { get; }

    /// <summary>Caption before the covered period.</summary>
    public string Period { get; }

    /// <summary>Caption before the list of sections.</summary>
    public string Contents { get; }

    /// <summary>Caption of the run statistics.</summary>
    public string Stats { get; }

    /// <summary>Shown when the issue has no notes.</summary>
    public string Empty { get; }

    /// <summary>Imprint line.</summary>
    public string GeneratedBy { get; }

    /// <summary>Caption before the model that wrote the notes.</summary>
    public string Editor { get; }

    /// <summary>Caption before the model that selected the posts.</summary>
    public string Triage { get; }

    /// <summary>Label of <see cref="IssueStats.Collected"/>.</summary>
    public string StatCollected { get; }

    /// <summary>Label of <see cref="IssueStats.FilteredByRules"/>.</summary>
    public string StatFilteredByRules { get; }

    /// <summary>Label of <see cref="IssueStats.AdsByModel"/>.</summary>
    public string StatAdsByModel { get; }

    /// <summary>Label of <see cref="IssueStats.SkippedByModel"/>.</summary>
    public string StatSkippedByModel { get; }

    /// <summary>Label of <see cref="IssueStats.Duplicates"/>.</summary>
    public string StatDuplicates { get; }

    /// <summary>Label of <see cref="IssueStats.SkippedByLimits"/>.</summary>
    public string StatSkippedByLimits { get; }

    /// <summary>Label of <see cref="IssueStats.Failed"/>.</summary>
    public string StatFailed { get; }

    /// <summary>Label of <see cref="IssueStats.FailedSources"/>.</summary>
    public string StatFailedSources { get; }

    /// <summary>Label of <see cref="IssueStats.Notes"/>.</summary>
    public string StatNotes { get; }

    /// <summary>Returns labels for <paramref name="language"/> (two-letter code) showing times in <paramref name="timeZone"/>.</summary>
    public static IssueLabels For(string? language, TimeZoneInfo timeZone)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var dash = code.IndexOfAny(['-', '_']);
        if (dash > 0)
            code = code[..dash];
        return new IssueLabels(code, timeZone);
    }

    /// <summary>Converts to the display time zone.</summary>
    public DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, _timeZone);

    /// <summary>"Выпуск № 42" / "Issue No. 42".</summary>
    public string FormatIssueNumber(long number) =>
        _cyrillic ? $"{IssueWord} №{Nbsp}{number.ToString(Culture)}" : $"{IssueWord}{Nbsp}{number.ToString(Culture)}";

    /// <summary>"3 декабря 2026" / "December 3, 2026".</summary>
    public string FormatDate(DateTimeOffset value) => DayMonthYear(ToLocal(value));

    /// <summary>"Четверг, 3 декабря 2026" / "Thursday, December 3, 2026".</summary>
    public string FormatLongDate(DateTimeOffset value)
    {
        var local = ToLocal(value);
        var weekday = Clean(local.ToString("dddd", Culture));
        return Culture.TextInfo.ToUpper(weekday[0]) + weekday[1..] + ", " + DayMonthYear(local);
    }

    /// <summary>Time of day: "09:00" / "9:00 AM".</summary>
    public string FormatTime(DateTimeOffset value) => TimeOfDay(ToLocal(value));

    /// <summary>
    /// The covered period: "3 декабря 2026, 06:00–12:00" within a day,
    /// "2 декабря, 09:00 — 3 декабря 2026, 09:00" across days (English uses a spaced en dash).
    /// </summary>
    public string FormatPeriod(DateTimeOffset from, DateTimeOffset to)
    {
        var a = ToLocal(from);
        var b = ToLocal(to);
        if (a.Date == b.Date)
            return $"{DayMonthYear(b)}, {TimeOfDay(a)}–{TimeOfDay(b)}";

        var start = a.Year == b.Year ? DayMonth(a) : DayMonthYear(a);
        var dash = _cyrillic ? " — " : " – ";
        return $"{start}, {TimeOfDay(a)}{dash}{DayMonthYear(b)}, {TimeOfDay(b)}";
    }

    /// <summary>
    /// Publication time of a post: only the time when it falls on the same day as <paramref name="reference"/>,
    /// otherwise a short date with the time ("2 дек., 21:15" / "Dec 2, 9:15 PM").
    /// </summary>
    public string FormatSourceTime(DateTimeOffset published, DateTimeOffset reference)
    {
        var p = ToLocal(published);
        var r = ToLocal(reference);
        if (p.Date == r.Date)
            return TimeOfDay(p);

        var date = _cyrillic ? p.ToString("d MMM", Culture) : p.ToString("MMM d", Culture);
        if (p.Year != r.Year)
            date += " " + p.ToString("yyyy", Culture);
        return Clean(date).Replace(' ', Nbsp) + ", " + TimeOfDay(p);
    }

    private string DayMonthYear(DateTimeOffset local) =>
        Clean(local.ToString(_cyrillic ? "d MMMM yyyy" : "MMMM d, yyyy", Culture));

    private string DayMonth(DateTimeOffset local) =>
        Clean(local.ToString(_cyrillic ? "d MMMM" : "MMMM d", Culture));

    private string TimeOfDay(DateTimeOffset local) =>
        Clean(local.ToString(_cyrillic ? "HH:mm" : "h:mm tt", Culture)).Replace(' ', Nbsp);

    /// <summary>ICU puts narrow no-break spaces into some patterns; print fonts may lack the glyph.</summary>
    private static string Clean(string s) => s.Replace(' ', Nbsp);
}
