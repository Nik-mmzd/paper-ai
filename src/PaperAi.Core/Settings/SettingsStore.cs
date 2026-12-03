using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace PaperAi.Core.Settings;

/// <summary>Reads and writes <see cref="AppSettings"/>.</summary>
public interface ISettingsStore
{
    /// <summary>Returns a copy of the current settings; changing it has no effect until <see cref="SaveAsync"/>.</summary>
    AppSettings Get();

    /// <summary>Validates, stores and publishes new settings.</summary>
    Task SaveAsync(AppSettings settings, CancellationToken ct);

    /// <summary>Raised after settings are saved.</summary>
    event EventHandler? Changed;
}

/// <summary>Settings in a JSON file. Writes are atomic; a broken file is kept aside and replaced by defaults.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly CultureInfo _systemCulture;
    private readonly ILogger<JsonSettingsStore> _logger;
    private readonly Lock _lock = new();
    private AppSettings _current;

    /// <summary>Loads settings from <paramref name="path"/>, creating defaults when the file is missing.</summary>
    public JsonSettingsStore(string path, ILogger<JsonSettingsStore> logger, CultureInfo? systemCulture = null)
    {
        _path = path;
        _logger = logger;
        _systemCulture = systemCulture ?? CultureInfo.CurrentUICulture;
        _current = Load(_systemCulture);
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public AppSettings Get()
    {
        lock (_lock)
            return Clone(_current);
    }

    /// <inheritdoc />
    public async Task SaveAsync(AppSettings settings, CancellationToken ct)
    {
        var copy = Clone(settings);
        Normalize(copy, _systemCulture);
        var json = JsonSerializer.Serialize(copy, JsonOptions);

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await File.WriteAllTextAsync(temp, json, ct);
        File.Move(temp, _path, overwrite: true);

        lock (_lock)
            _current = copy;

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private AppSettings Load(CultureInfo systemCulture)
    {
        if (!File.Exists(_path))
        {
            var defaults = AppSettings.CreateDefault(systemCulture);
            WriteSync(defaults);
            return defaults;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonOptions)
                           ?? AppSettings.CreateDefault(systemCulture);
            var before = JsonSerializer.Serialize(settings, JsonOptions);
            var legacyProfiles = settings.Model?.HasLegacyProfiles == true;
            var oldVersion = settings.SchemaVersion;
            Normalize(settings, systemCulture);
            if (legacyProfiles)
                _logger.LogInformation("Model profiles of version 1 moved into presets: {Presets}",
                    string.Join(", ", settings.Model!.Presets.Select(p => p.Name)));
            if (oldVersion < AppSettings.CurrentSchemaVersion)
                _logger.LogInformation("Settings of format {Version} moved into the edition {Edition}", oldVersion, settings.Editions[0].Name);

            // What the repair changed is written back once: a name chosen once must stay the same after the next start,
            // moved settings are moved once. A file that cannot be written now is written with the next save.
            if (JsonSerializer.Serialize(settings, JsonOptions) != before)
            {
                try
                {
                    WriteSync(settings);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(e, "Could not rewrite the settings file now");
                }
            }

            return settings;
        }
        catch (JsonException e)
        {
            var backup = _path + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            _logger.LogError(e, "Settings file is not valid JSON; it was moved to {Backup} and defaults were restored", backup);
            File.Move(_path, backup, overwrite: true);
            var defaults = AppSettings.CreateDefault(systemCulture);
            WriteSync(defaults);
            return defaults;
        }
    }

    private void WriteSync(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>
    /// Moves the cheap and strong profiles of version 1 into presets with the ids "cheap" and "strong" (so their keys
    /// stay where they are in the secret store), then repairs the presets and the choice of the default ones.
    /// </summary>
    private static void NormalizePresets(ModelSettings m)
    {
        m.Presets = (m.Presets ?? []).Where(p => p is not null).ToList();
        if (m.HasLegacyProfiles && m.Presets.Count == 0)
        {
            var parallel = m.LegacyMaxParallelRequests ?? 4;
            ModelPreset Move(string id, ModelProfile profile) => new()
            {
                Id = id,
                Name = ModelPreset.SuggestName(profile),
                Provider = profile.Provider,
                BaseUrl = profile.BaseUrl,
                Model = profile.Model,
                PromptPricePerMillion = profile.PromptPricePerMillion,
                CompletionPricePerMillion = profile.CompletionPricePerMillion,
                MaxParallelRequests = parallel,
            };

            // A profile without a model was never set up (version 1 always wrote both); it would only be an empty
            // preset that cannot be saved. A set-up strong profile stays as a preset even when it was not used,
            // so neither the model nor its paid key is lost.
            if (m.LegacyCheap is { Model.Length: > 0 } cheap)
            {
                m.Presets.Add(Move("cheap", cheap));
                m.AnalysisPresetId = "cheap";
            }

            if (m.LegacyStrong is { Model.Length: > 0 } strong)
            {
                m.Presets.Add(Move("strong", strong));
                if (m.LegacyStrongSameAsCheap == false)
                    m.CompositionPresetId = "strong";
            }
        }

        m.LegacyCheap = null;
        m.LegacyStrong = null;
        m.LegacyStrongSameAsCheap = null;
        m.LegacyMaxParallelRequests = null;

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var preset in m.Presets)
        {
            preset.Id = (preset.Id ?? "").Trim();
            if (preset.Id.Length == 0 || !ids.Add(preset.Id))
            {
                preset.Id = ModelPreset.NewId();
                ids.Add(preset.Id);
            }

            preset.Provider = string.IsNullOrWhiteSpace(preset.Provider) ? "custom" : preset.Provider.Trim();
            preset.BaseUrl = (preset.BaseUrl ?? "").Trim();
            preset.Model = (preset.Model ?? "").Trim();
            preset.Name = string.IsNullOrWhiteSpace(preset.Name) ? ModelPreset.SuggestName(preset) : preset.Name.Trim();
            preset.MaxParallelRequests = Math.Clamp(preset.MaxParallelRequests, 1, 64);
            if (preset.PromptPricePerMillion < 0)
                preset.PromptPricePerMillion = null;
            if (preset.CompletionPricePerMillion < 0)
                preset.CompletionPricePerMillion = null;
        }

        if (m.FindPreset(m.AnalysisPresetId) is null)
            m.AnalysisPresetId = m.Presets.FirstOrDefault()?.Id ?? "";
        if (m.FindPreset(m.CompositionPresetId) is null || m.CompositionPresetId == m.AnalysisPresetId)
            m.CompositionPresetId = "";
    }

    /// <summary>Longest edition name kept.</summary>
    public const int MaxEditionNameLength = 80;

    /// <summary>
    /// Repairs missing sections and out-of-range numbers so the rest of the code can trust the values, and moves the
    /// settings of earlier formats into their current places. <paramref name="systemCulture"/> names the first edition
    /// when the interface language is the system one.
    /// </summary>
    internal static void Normalize(AppSettings s, CultureInfo? systemCulture = null)
    {
        s.SchemaVersion = AppSettings.CurrentSchemaVersion;
        s.General ??= new GeneralSettings();
        s.Filters ??= new FilterSettings();
        s.Model ??= new ModelSettings();
        s.PluginSettings = new Dictionary<string, Dictionary<string, string?>>(
            s.PluginSettings ?? [], StringComparer.OrdinalIgnoreCase);

        s.General.UiLanguage ??= "";
        // A header value: one line of printable characters.
        var agent = new string((s.General.UserAgent ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        s.General.UserAgent = agent.Length > 512 ? agent[..512] : agent;
        s.General.CacheTtlDays = Math.Clamp(s.General.CacheTtlDays, 1, 3650);

        s.Filters.TextPatterns = Clean(s.Filters.TextPatterns);
        s.Filters.LinkPatterns = Clean(s.Filters.LinkPatterns);

        var m = s.Model;
        NormalizePresets(m);
        if (m.MaxCostPerRunUsd <= 0)
            m.MaxCostPerRunUsd = null;
        if (m.MaxCostPer30DaysUsd <= 0)
            m.MaxCostPer30DaysUsd = null;

        var uiLanguage = s.General.UiLanguage.Length > 0
            ? s.General.UiLanguage
            : (systemCulture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        s.Editions = (s.Editions ?? []).Where(e => e is not null).ToList();
        MoveLegacySections(s, uiLanguage);
        NormalizeEditions(s, uiLanguage);
    }

    /// <summary>
    /// Settings of version 2 and earlier were one edition: their content, limits, look, output and schedule become the
    /// edition <see cref="Edition.MainId"/>, to which the database migration gives the sources, issues and runs of that
    /// time. Settings without any edition get one the same way, with defaults where nothing is stored.
    /// </summary>
    private static void MoveLegacySections(AppSettings s, string uiLanguage)
    {
        var m = s.Model;
        if (s.LegacySchedule?.LegacyRunMissedOnStartup is { } runMissed)
            s.General.RunMissedOnStartup = runMissed;

        if (s.Editions.Count == 0)
        {
            s.Editions.Add(new Edition
            {
                Id = Edition.MainId,
                Name = DefaultContent.EditionName(uiLanguage),
                Content = new EditionContent
                {
                    IssueLanguage = m.LegacyIssueLanguage ?? "en",
                    Rubrics = m.LegacyRubrics ?? [],
                    EditorialInstructions = m.LegacyEditorialInstructions ?? "",
                    CompositionBudgetChars = m.LegacyCompositionBudgetChars ?? new EditionContent().CompositionBudgetChars,
                },
                Collection = s.LegacyCollection ?? new CollectionSettings(),
                Issue = s.LegacyIssue ?? new IssueSettings(),
                Output = s.LegacyOutput ?? new OutputSettings(),
                Schedule = s.LegacySchedule ?? new ScheduleSettings(),
            });
        }

        s.LegacyCollection = null;
        s.LegacyIssue = null;
        s.LegacyOutput = null;
        s.LegacySchedule = null;
        m.LegacyIssueLanguage = null;
        m.LegacyRubrics = null;
        m.LegacyEditorialInstructions = null;
        m.LegacyCompositionBudgetChars = null;
    }

    private static void NormalizeEditions(AppSettings s, string uiLanguage)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var e in s.Editions)
        {
            e.Id = (e.Id ?? "").Trim();
            if (e.Id.Length == 0 || !ids.Add(e.Id))
            {
                e.Id = Edition.NewId();
                ids.Add(e.Id);
            }

            e.Content ??= new EditionContent();
            e.Models ??= new EditionModels();
            e.Collection ??= new CollectionSettings();
            e.Issue ??= new IssueSettings();
            e.Output ??= new OutputSettings();
            e.Schedule ??= new ScheduleSettings();

            var content = e.Content;
            content.IssueLanguage = IssueLanguages.Normalize(content.IssueLanguage);
            content.Rubrics = Clean(content.Rubrics);
            if (content.Rubrics.Count == 0)
                content.Rubrics = DefaultContent.Rubrics(content.IssueLanguage).ToList();
            content.EditorialInstructions ??= "";
            content.CompositionBudgetChars = Math.Clamp(content.CompositionBudgetChars, 2000, 1_000_000);

            // A preset removed since then means the default of the program again.
            e.Models.AnalysisPresetId = s.Model.FindPreset((e.Models.AnalysisPresetId ?? "").Trim())?.Id ?? "";
            e.Models.CompositionPresetId = s.Model.FindPreset((e.Models.CompositionPresetId ?? "").Trim())?.Id ?? "";

            var c = e.Collection;
            c.LookbackHours = Math.Clamp(c.LookbackHours, 1, 24 * 365);
            c.ThreadDepth = Math.Clamp(c.ThreadDepth, 0, 20);
            c.MaxItemsPerSource = Math.Clamp(c.MaxItemsPerSource, 1, 10_000);
            c.MaxItemsPerRun = Math.Clamp(c.MaxItemsPerRun, 1, 100_000);
            c.IssueMaxPerSource = Math.Clamp(c.IssueMaxPerSource, 0, 10_000);
            c.IssueMaxNews = Math.Clamp(c.IssueMaxNews, 0, 100_000);
            c.MaxTextChars = Math.Clamp(c.MaxTextChars, 200, 200_000);
            c.DedupMemoryDays = Math.Clamp(c.DedupMemoryDays, 0, 365);

            var issue = e.Issue;
            issue.Template = string.IsNullOrWhiteSpace(issue.Template) ? "newspaper" : issue.Template.Trim();
            issue.PaperSize = string.IsNullOrWhiteSpace(issue.PaperSize) ? "A4" : issue.PaperSize.Trim();
            issue.FontScalePercent = Math.Clamp(issue.FontScalePercent, 50, 200);
            issue.PublicationNames = Clean(issue.PublicationNames);
            if (issue.PublicationNames.Count == 0)
                issue.PublicationNames = DefaultContent.PublicationNames(content.IssueLanguage).ToList();
            issue.FixedPublicationName = (issue.FixedPublicationName ?? "").Trim();
            if (!Enum.IsDefined(issue.PublicationNameMode))
                issue.PublicationNameMode = PublicationNameMode.EachIssue;
            issue.EnsureFixedPublicationName(Random.Shared);

            var o = e.Output;
            o.PdfFolder = (o.PdfFolder ?? "").Trim();
            o.MarkdownFolder = (o.MarkdownFolder ?? "").Trim();
            if (string.IsNullOrWhiteSpace(o.FileNameTemplate))
                o.FileNameTemplate = new OutputSettings().FileNameTemplate;
            o.PrinterName = (o.PrinterName ?? "").Trim();
            o.PrintCopies = Math.Clamp(o.PrintCopies, 1, 99);
            o.PrintMaxPages = Math.Clamp(o.PrintMaxPages, 1, 999);
            o.Formats = (o.Formats ?? [])
                .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Id))
                .GroupBy(f => f.Id.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => new FormatOutputSettings { Id = g.Key, Enabled = g.Last().Enabled, Folder = (g.Last().Folder ?? "").Trim() })
                .ToList();

            e.Schedule.Rules = NormalizeRules(e.Schedule.Rules);
            e.Schedule.LegacyRunMissedOnStartup = null;

            // Names tell the editions apart in the interface and on the command line.
            var name = string.Join(' ', (e.Name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length > MaxEditionNameLength)
                name = name[..MaxEditionNameLength].TrimEnd();
            if (name.Length == 0)
                name = DefaultContent.EditionName(uiLanguage);
            var unique = name;
            for (var i = 2; !names.Add(unique); i++)
            {
                var suffix = $" ({i})";
                unique = name[..Math.Min(name.Length, MaxEditionNameLength - suffix.Length)].TrimEnd() + suffix;
            }

            e.Name = unique;
        }
    }

    /// <summary>Keeps rules with a valid time and at least one day; equal rules are merged.</summary>
    private static List<ScheduleRule> NormalizeRules(List<ScheduleRule>? rules)
    {
        var result = new List<ScheduleRule>();
        foreach (var rule in rules ?? [])
        {
            if (rule is null || !Scheduling.ScheduleCalendar.TryParseTime(rule.Time, out var time))
                continue;
            var days = (rule.Days ?? []).Where(Enum.IsDefined).Distinct().Order().ToList();
            if (days.Count == 0)
                continue;
            var text = Scheduling.ScheduleCalendar.FormatTime(time);
            if (result.Any(r => r.Time == text && r.Days.SequenceEqual(days)))
                continue;
            result.Add(new ScheduleRule { Days = days, Time = text });
        }

        return result;
    }

    private static List<string> Clean(List<string>? list) =>
        (list ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();

    private static AppSettings Clone(AppSettings s) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, JsonOptions), JsonOptions)!;
}
