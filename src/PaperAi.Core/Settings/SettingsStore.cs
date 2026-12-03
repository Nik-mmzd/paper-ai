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
    private readonly ILogger<JsonSettingsStore> _logger;
    private readonly Lock _lock = new();
    private AppSettings _current;

    /// <summary>Loads settings from <paramref name="path"/>, creating defaults when the file is missing.</summary>
    public JsonSettingsStore(string path, ILogger<JsonSettingsStore> logger, CultureInfo? systemCulture = null)
    {
        _path = path;
        _logger = logger;
        _current = Load(systemCulture ?? CultureInfo.CurrentUICulture);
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
        Normalize(copy);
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
            var fixedName = settings.Issue?.FixedPublicationName;
            var legacyProfiles = settings.Model?.HasLegacyProfiles == true;
            Normalize(settings);
            if (legacyProfiles)
                _logger.LogInformation("Model profiles of version 1 moved into presets: {Presets}",
                    string.Join(", ", settings.Model!.Presets.Select(p => p.Name)));

            // A name chosen once must stay the same after the next start; moved profiles are written once. A file
            // that cannot be written now is written with the next save.
            if (fixedName != settings.Issue!.FixedPublicationName || legacyProfiles)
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

    /// <summary>Repairs missing sections and out-of-range numbers so the rest of the code can trust the values.</summary>
    internal static void Normalize(AppSettings s)
    {
        s.SchemaVersion = AppSettings.CurrentSchemaVersion;
        s.General ??= new GeneralSettings();
        s.Collection ??= new CollectionSettings();
        s.Filters ??= new FilterSettings();
        s.Model ??= new ModelSettings();
        s.Issue ??= new IssueSettings();
        s.Output ??= new OutputSettings();
        s.PluginSettings = new Dictionary<string, Dictionary<string, string?>>(
            s.PluginSettings ?? [], StringComparer.OrdinalIgnoreCase);

        s.General.UiLanguage ??= "";
        // A header value: one line of printable characters.
        var agent = new string((s.General.UserAgent ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        s.General.UserAgent = agent.Length > 512 ? agent[..512] : agent;
        s.General.CacheTtlDays = Math.Clamp(s.General.CacheTtlDays, 1, 3650);

        var c = s.Collection;
        c.LookbackHours = Math.Clamp(c.LookbackHours, 1, 24 * 365);
        c.ThreadDepth = Math.Clamp(c.ThreadDepth, 0, 20);
        c.MaxItemsPerSource = Math.Clamp(c.MaxItemsPerSource, 1, 10_000);
        c.MaxItemsPerRun = Math.Clamp(c.MaxItemsPerRun, 1, 100_000);
        c.IssueMaxPerSource = Math.Clamp(c.IssueMaxPerSource, 0, 10_000);
        c.IssueMaxNews = Math.Clamp(c.IssueMaxNews, 0, 100_000);
        c.MaxTextChars = Math.Clamp(c.MaxTextChars, 200, 200_000);
        c.DedupMemoryDays = Math.Clamp(c.DedupMemoryDays, 0, 365);

        s.Filters.TextPatterns = Clean(s.Filters.TextPatterns);
        s.Filters.LinkPatterns = Clean(s.Filters.LinkPatterns);

        var m = s.Model;
        m.IssueLanguage = IssueLanguages.Normalize(m.IssueLanguage);
        m.Rubrics = Clean(m.Rubrics);
        if (m.Rubrics.Count == 0)
            m.Rubrics = DefaultContent.Rubrics(m.IssueLanguage).ToList();
        m.EditorialInstructions ??= "";
        NormalizePresets(m);
        m.CompositionBudgetChars = Math.Clamp(m.CompositionBudgetChars, 2000, 1_000_000);
        if (m.MaxCostPerRunUsd <= 0)
            m.MaxCostPerRunUsd = null;
        if (m.MaxCostPer30DaysUsd <= 0)
            m.MaxCostPer30DaysUsd = null;

        s.Issue.Template = string.IsNullOrWhiteSpace(s.Issue.Template) ? "newspaper" : s.Issue.Template.Trim();
        s.Issue.PaperSize = string.IsNullOrWhiteSpace(s.Issue.PaperSize) ? "A4" : s.Issue.PaperSize.Trim();
        s.Issue.FontScalePercent = Math.Clamp(s.Issue.FontScalePercent, 50, 200);
        s.Issue.PublicationNames = Clean(s.Issue.PublicationNames);
        if (s.Issue.PublicationNames.Count == 0)
            s.Issue.PublicationNames = DefaultContent.PublicationNames(m.IssueLanguage).ToList();
        s.Issue.FixedPublicationName = (s.Issue.FixedPublicationName ?? "").Trim();
        if (!Enum.IsDefined(s.Issue.PublicationNameMode))
            s.Issue.PublicationNameMode = PublicationNameMode.EachIssue;
        s.Issue.EnsureFixedPublicationName(Random.Shared);

        s.Output.PdfFolder ??= "";
        s.Output.MarkdownFolder ??= "";
        if (string.IsNullOrWhiteSpace(s.Output.FileNameTemplate))
            s.Output.FileNameTemplate = new OutputSettings().FileNameTemplate;
        s.Output.PrinterName = (s.Output.PrinterName ?? "").Trim();
        s.Output.PrintCopies = Math.Clamp(s.Output.PrintCopies, 1, 99);
        s.Output.PrintMaxPages = Math.Clamp(s.Output.PrintMaxPages, 1, 999);
        s.Output.Formats = (s.Output.Formats ?? [])
            .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Id))
            .GroupBy(f => f.Id.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new FormatOutputSettings { Id = g.Key, Enabled = g.Last().Enabled, Folder = (g.Last().Folder ?? "").Trim() })
            .ToList();

        s.Schedule ??= new ScheduleSettings();
        s.Schedule.Rules = NormalizeRules(s.Schedule.Rules);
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
