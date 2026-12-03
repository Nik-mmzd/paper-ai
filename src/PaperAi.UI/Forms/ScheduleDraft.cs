using System.Globalization;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;

namespace PaperAi.UI.Forms;

/// <summary>One time of day being edited, with its days of the week.</summary>
public sealed class ScheduleRuleDraft
{
    /// <summary>Days the time applies to.</summary>
    public HashSet<DayOfWeek> Days { get; } = [];

    /// <summary>Time as the time input gives it, <c>HH:mm</c>.</summary>
    public string Time { get; set; } = "07:00";

    /// <summary>The time can be read.</summary>
    public bool HasValidTime => ScheduleCalendar.TryParseTime(Time, out _);

    /// <summary>The rule can be saved.</summary>
    public bool IsValid => Days.Count > 0 && HasValidTime;

    /// <summary>Turns a day on or off.</summary>
    public void Toggle(DayOfWeek day)
    {
        if (!Days.Remove(day))
            Days.Add(day);
    }
}

/// <summary>The schedule being edited on the "Schedule and output" screen.</summary>
public sealed class ScheduleDraft
{
    /// <summary>Run by the schedule.</summary>
    public bool Enabled { get; set; }

    /// <summary>Catch up a run missed while the computer was off.</summary>
    public bool RunMissedOnStartup { get; set; }

    /// <summary>Times of day.</summary>
    public List<ScheduleRuleDraft> Rules { get; } = [];

    /// <summary>The rules that will be saved.</summary>
    public IEnumerable<ScheduleRuleDraft> ValidRules => Rules.Where(r => r.IsValid);

    /// <summary>Some rule cannot be saved (no days or no time); it is shown with an error and dropped on save.</summary>
    public bool HasInvalidRules => Rules.Any(r => !r.IsValid);

    /// <summary>Copies the stored schedule.</summary>
    public static ScheduleDraft From(ScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var draft = new ScheduleDraft { Enabled = settings.Enabled, RunMissedOnStartup = settings.RunMissedOnStartup };
        foreach (var rule in settings.Rules)
        {
            var item = new ScheduleRuleDraft { Time = rule.Time };
            item.Days.UnionWith(rule.Days);
            draft.Rules.Add(item);
        }

        return draft;
    }

    /// <summary>Turns the schedule on; adds a daily morning time when there is none, so it does something.</summary>
    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        if (enabled && Rules.Count == 0)
            AddRule();
    }

    /// <summary>Adds a daily time: 07:00 for the first one, 18:00 after that.</summary>
    public ScheduleRuleDraft AddRule()
    {
        var rule = new ScheduleRuleDraft { Time = Rules.Count == 0 ? "07:00" : "18:00" };
        rule.Days.UnionWith(Enum.GetValues<DayOfWeek>());
        Rules.Add(rule);
        return rule;
    }

    /// <summary>The rules in the stored form.</summary>
    public List<ScheduleRule> ToRules() =>
        ValidRules.Select(r =>
        {
            ScheduleCalendar.TryParseTime(r.Time, out var time);
            return new ScheduleRule { Days = r.Days.Order().ToList(), Time = ScheduleCalendar.FormatTime(time) };
        }).ToList();

    /// <summary>Writes the draft into settings.</summary>
    public void ApplyTo(ScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Enabled = Enabled;
        settings.RunMissedOnStartup = RunMissedOnStartup;
        settings.Rules = ToRules();
    }

    /// <summary>When the draft would run next after <paramref name="now"/>.</summary>
    public DateTimeOffset? NextRun(DateTimeOffset now, TimeZoneInfo zone) =>
        Enabled ? ScheduleCalendar.Next(ToRules(), now, zone) : null;

    /// <summary>A string that changes whenever the draft does, to detect unsaved changes.</summary>
    public string Snapshot() => string.Join('\u001e',
        Enabled, RunMissedOnStartup,
        string.Join('\u001f', Rules.Select(r => r.Time + ":" + string.Join(',', r.Days.Order()))));

    /// <summary>Days of the week starting from the first day of the week of the culture.</summary>
    public static IReadOnlyList<DayOfWeek> WeekOrder(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var first = (int)culture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(0, 7).Select(i => (DayOfWeek)((first + i) % 7)).ToList();
    }

    /// <summary>Short day name with a capital letter: "Пн", "Mon".</summary>
    public static string ShortDayName(DayOfWeek day, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var name = culture.DateTimeFormat.GetAbbreviatedDayName(day);
        return name.Length == 0 ? name : char.ToUpper(name[0], culture) + name[1..];
    }
}
