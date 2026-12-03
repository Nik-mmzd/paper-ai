using System.Globalization;
using System.Text.Json.Serialization;

namespace PaperAi.Core.Settings;

/// <summary>All user settings. Stored as JSON in the data folder. Secrets are not stored here.</summary>
public sealed class AppSettings
{
    /// <summary>Current settings format version.</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>Settings format version.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Interface language and housekeeping.</summary>
    public GeneralSettings General { get; set; } = new();

    /// <summary>Collection window and volume limits.</summary>
    public CollectionSettings Collection { get; set; } = new();

    /// <summary>Free ad filters applied before the model.</summary>
    public FilterSettings Filters { get; set; } = new();

    /// <summary>Model profiles and editorial settings.</summary>
    public ModelSettings Model { get; set; } = new();

    /// <summary>Look of the issue.</summary>
    public IssueSettings Issue { get; set; } = new();

    /// <summary>Where finished issues go.</summary>
    public OutputSettings Output { get; set; } = new();

    /// <summary>When runs start by themselves.</summary>
    public ScheduleSettings Schedule { get; set; } = new();

    /// <summary>Non-secret plugin settings by plugin id. Secret fields live in the secret store.</summary>
    public Dictionary<string, Dictionary<string, string?>> PluginSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates defaults for a user whose system language is <paramref name="culture"/>.</summary>
    public static AppSettings CreateDefault(CultureInfo culture)
    {
        var language = culture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
        var settings = new AppSettings();
        settings.General.SetupDone = false;
        settings.Model.IssueLanguage = language;
        settings.Model.Rubrics = DefaultContent.Rubrics(language).ToList();
        settings.Model.EditorialInstructions = DefaultContent.EditorialInstructions(language);
        settings.Filters.TextPatterns = DefaultContent.AdTextPatterns.ToList();
        settings.Issue.PublicationNames = DefaultContent.PublicationNames(language).ToList();
        return settings;
    }
}

/// <summary>General settings.</summary>
public sealed class GeneralSettings
{
    /// <summary>Interface language code (<c>en</c>, <c>ru</c>); empty means the system language.</summary>
    public string UiLanguage { get; set; } = "";

    /// <summary>Posts older than this are deleted from the cache. Issues are kept.</summary>
    public int CacheTtlDays { get; set; } = 30;

    /// <summary>
    /// The first-run wizard was finished or skipped. New settings start with <c>false</c>; settings written before
    /// the wizard existed have no such value and count as set up.
    /// </summary>
    public bool SetupDone { get; set; } = true;

    /// <summary>
    /// Closing the window leaves the program in the tray, where the schedule keeps working. When off, closing the
    /// window quits the program.
    /// </summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Once a day ask GitHub whether a newer version of the application or of a plugin is out.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>User-Agent sent to sites when feeds and articles are downloaded; empty means the built-in one.</summary>
    public string UserAgent { get; set; } = "";
}

/// <summary>Collection window and limits.</summary>
public sealed class CollectionSettings
{
    /// <summary>In "since last run" mode posts older than now minus this are ignored.</summary>
    public int LookbackHours { get; set; } = 24;

    /// <summary>How deep replies are glued to the original post; 0 disables threads.</summary>
    public int ThreadDepth { get; set; } = 3;

    /// <summary>Maximum posts taken from one source per run; the freshest are kept.</summary>
    public int MaxItemsPerSource { get; set; } = 100;

    /// <summary>Maximum posts per run; the freshest are kept.</summary>
    public int MaxItemsPerRun { get; set; } = 500;

    /// <summary>
    /// After the model has rated the news: at most this many news of one source go into the issue, the most
    /// important first. The rest is not carried over to the next issue. 0 means no limit.
    /// </summary>
    public int IssueMaxPerSource { get; set; }

    /// <summary>
    /// After the model has rated the news: at most this many news go into the issue, the most important first;
    /// repeats of one news count once. The rest is not carried over to the next issue. 0 means no limit.
    /// </summary>
    public int IssueMaxNews { get; set; }

    /// <summary>Post or article text is cut to this many characters before it is sent to the model.</summary>
    public int MaxTextChars { get; set; } = 6000;

    /// <summary>How many days of published headlines are used to suppress repeats.</summary>
    public int DedupMemoryDays { get; set; } = 3;
}

/// <summary>Free ad filters.</summary>
public sealed class FilterSettings
{
    /// <summary>Treat posts with an ad marking token (erid) in the text or in any link as ads.</summary>
    public bool EridEnabled { get; set; } = true;

    /// <summary>
    /// Phrases that mark a post as an ad. Matching ignores case. An entry wrapped in slashes,
    /// like <c>/promo\s*code/</c>, is a regular expression.
    /// </summary>
    public List<string> TextPatterns { get; set; } = [];

    /// <summary>Address fragments that mark a post as an ad when any of its links contains them.</summary>
    public List<string> LinkPatterns { get; set; } = [];
}

/// <summary>Model presets and editorial settings.</summary>
public sealed class ModelSettings
{
    /// <summary>Models the user has set up, each with its own key.</summary>
    public List<ModelPreset> Presets { get; set; } = [];

    /// <summary>Preset that triages posts and writes their summaries, by <see cref="ModelPreset.Id"/>.</summary>
    public string AnalysisPresetId { get; set; } = "";

    /// <summary>Preset that composes the notes of the issue; empty means the analysis preset.</summary>
    public string CompositionPresetId { get; set; } = "";

    /// <summary>Language of the issue, a two-letter code.</summary>
    public string IssueLanguage { get; set; } = "en";

    /// <summary>Rubrics the model must choose from. The last one is the catch-all.</summary>
    public List<string> Rubrics { get; set; } = [];

    /// <summary>What is interesting, what to drop, tone and length. Edited by the user.</summary>
    public string EditorialInstructions { get; set; } = "";

    /// <summary>
    /// Characters of post summaries sent in one composition request; larger rubrics are split.
    /// </summary>
    public int CompositionBudgetChars { get; set; } = 24000;

    /// <summary>Stop asking the model when a run has cost this much (US dollars); empty means no limit.</summary>
    public decimal? MaxCostPerRunUsd { get; set; }

    /// <summary>Stop asking the model when the last 30 days have cost this much (US dollars); empty means no limit.</summary>
    public decimal? MaxCostPer30DaysUsd { get; set; }

    /// <summary>Profile of the cheap model in settings of version 1; moved into a preset with the id "cheap".</summary>
    [JsonPropertyName("cheap")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ModelProfile? LegacyCheap { get; set; }

    /// <summary>Profile of the strong model in settings of version 1; moved into a preset with the id "strong".</summary>
    [JsonPropertyName("strong")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ModelProfile? LegacyStrong { get; set; }

    /// <summary>Whether version 1 used the cheap profile for composition too.</summary>
    [JsonPropertyName("strongSameAsCheap")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyStrongSameAsCheap { get; set; }

    /// <summary>Parallel requests of version 1, now a property of each preset.</summary>
    [JsonPropertyName("maxParallelRequests")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyMaxParallelRequests { get; set; }

    /// <summary>Whether the settings still hold the model profiles of version 1.</summary>
    [JsonIgnore]
    public bool HasLegacyProfiles => LegacyCheap is not null || LegacyStrong is not null;

    /// <summary>The preset with the id, or <c>null</c>.</summary>
    public ModelPreset? FindPreset(string? id) =>
        string.IsNullOrEmpty(id) ? null : Presets.FirstOrDefault(p => p.Id == id);

    /// <summary>The preset for analysis; an empty one when none is set up (creating its client then fails).</summary>
    public ModelPreset AnalysisPreset() => FindPreset(AnalysisPresetId) ?? new ModelPreset();

    /// <summary>The preset for composition: its own or the analysis preset.</summary>
    public ModelPreset CompositionPreset() => FindPreset(CompositionPresetId) ?? AnalysisPreset();

    /// <summary>Whether the analysis preset has an address and a model.</summary>
    [JsonIgnore]
    public bool IsModelSetUp => AnalysisPreset() is { BaseUrl.Length: > 0, Model.Length: > 0 };

    /// <summary>Returns the secret name holding the API key of a preset.</summary>
    public static string ApiKeySecretName(string presetId) => $"model.{presetId}.apiKey";
}

/// <summary>Connection to a model provider with an OpenAI-compatible API.</summary>
public class ModelProfile
{
    /// <summary>Preset identifier (see <c>ProviderPresets</c>) or <c>custom</c>.</summary>
    public string Provider { get; set; } = "openrouter";

    /// <summary>API base address, for example <c>https://openrouter.ai/api/v1</c>.</summary>
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    /// <summary>Model identifier as the provider names it.</summary>
    public string Model { get; set; } = "";

    /// <summary>Price of input tokens, US dollars per million; empty means "take it from the provider if it tells".</summary>
    public decimal? PromptPricePerMillion { get; set; }

    /// <summary>Price of output tokens, US dollars per million; empty means "take it from the provider if it tells".</summary>
    public decimal? CompletionPricePerMillion { get; set; }
}

/// <summary>
/// A model the user has set up under a name of their own, for example <c>local-ollama-qwen3</c>: a connection, its
/// own API key in the secret store and how many requests it takes at once.
/// </summary>
public sealed class ModelPreset : ModelProfile
{
    /// <summary>Stable identifier; names the key in the secret store and does not change with the name.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name shown to the user.</summary>
    public string Name { get; set; } = "";

    /// <summary>Maximum parallel requests; a local model or a free plan may need 1.</summary>
    public int MaxParallelRequests { get; set; } = 4;

    /// <summary>A new identifier, unique in practice.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>A name made of the provider and the model, for presets created without one.</summary>
    public static string SuggestName(ModelProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var model = (profile.Model ?? "").Trim();
        var slash = model.LastIndexOf('/');
        if (slash >= 0)
            model = model[(slash + 1)..];
        var provider = (profile.Provider ?? "").Trim();
        return string.Join('-', new[] { provider, model }.Where(x => x.Length > 0)) is { Length: > 0 } name ? name : "model";
    }
}

/// <summary>Look of the issue.</summary>
public sealed class IssueSettings
{
    /// <summary>Template for the printable issue: <c>newspaper</c> or <c>digest</c>, or a user template.</summary>
    public string Template { get; set; } = "newspaper";

    /// <summary>Paper size: <c>A4</c>, <c>A5</c> or <c>Letter</c>.</summary>
    public string PaperSize { get; set; } = "A4";

    /// <summary>Font size relative to the template default, in percent.</summary>
    public int FontScalePercent { get; set; } = 100;

    /// <summary>Publication names for the masthead; each issue gets one of them at random.</summary>
    public List<string> PublicationNames { get; set; } = [];

    /// <summary>How the name of a new issue is chosen.</summary>
    public PublicationNameMode PublicationNameMode { get; set; } = PublicationNameMode.EachIssue;

    /// <summary>The name chosen once, for <see cref="PublicationNameMode.Fixed"/>; kept valid by the settings store.</summary>
    public string FixedPublicationName { get; set; } = "";

    /// <summary>Picks the name for a new issue.</summary>
    public string PickPublicationName(Random random)
    {
        if (PublicationNames.Count == 0)
            return "Paper AI";
        if (PublicationNameMode == PublicationNameMode.Fixed && PublicationNames.Contains(FixedPublicationName))
            return FixedPublicationName;
        return PublicationNames[random.Next(PublicationNames.Count)];
    }

    /// <summary>
    /// For <see cref="PublicationNameMode.Fixed"/>: picks a name at random when none is chosen or the chosen one is no
    /// longer in the list. Returns whether the choice changed.
    /// </summary>
    public bool EnsureFixedPublicationName(Random random)
    {
        if (PublicationNameMode != PublicationNameMode.Fixed || PublicationNames.Count == 0 || PublicationNames.Contains(FixedPublicationName))
            return false;
        FixedPublicationName = PublicationNames[random.Next(PublicationNames.Count)];
        return true;
    }
}

/// <summary>How issues get their publication name.</summary>
public enum PublicationNameMode
{
    /// <summary>Every issue gets a name picked at random from the list.</summary>
    EachIssue,
    /// <summary>One name is picked at random once and used for every issue.</summary>
    Fixed,
}

/// <summary>Output after a run.</summary>
public sealed class OutputSettings
{
    /// <summary>Save a PDF to <see cref="PdfFolder"/>.</summary>
    public bool PdfEnabled { get; set; } = true;

    /// <summary>Folder for PDF files; empty means the default output folder.</summary>
    public string PdfFolder { get; set; } = "";

    /// <summary>Save Markdown to <see cref="MarkdownFolder"/>.</summary>
    public bool MarkdownEnabled { get; set; }

    /// <summary>Folder for Markdown files; empty means the default output folder.</summary>
    public string MarkdownFolder { get; set; } = "";

    /// <summary>
    /// File name without extension. Placeholders: <c>{publication}</c>, <c>{date}</c>, <c>{date:format}</c>, <c>{id}</c>.
    /// </summary>
    public string FileNameTemplate { get; set; } = "{publication} {date:yyyy-MM-dd HH-mm}";

    /// <summary>Print issues of scheduled runs (and of <c>--run</c>, which external schedulers use).</summary>
    public bool PrintEnabled { get; set; }

    /// <summary>Printer name as Windows knows it; empty means the default printer.</summary>
    public string PrinterName { get; set; } = "";

    /// <summary>Number of copies.</summary>
    public int PrintCopies { get; set; } = 1;

    /// <summary>Print on both sides of the sheet (long edge).</summary>
    public bool PrintTwoSided { get; set; }

    /// <summary>
    /// Safety limit: an issue with more pages is not sent to the printer, a notification is shown instead.
    /// Does not apply to PDF files.
    /// </summary>
    public int PrintMaxPages { get; set; } = 8;

    /// <summary>File formats of presentation plugins to save after a run, by format id (<c>plugin:format</c>).</summary>
    public List<FormatOutputSettings> Formats { get; set; } = [];
}

/// <summary>Saving an issue in a file format of a presentation plugin.</summary>
public sealed class FormatOutputSettings
{
    /// <summary>Format id, <c>plugin:format</c>.</summary>
    public string Id { get; set; } = "";

    /// <summary>Save after every run.</summary>
    public bool Enabled { get; set; }

    /// <summary>Folder; empty means the default output folder.</summary>
    public string Folder { get; set; } = "";
}

/// <summary>Runs on a timetable.</summary>
public sealed class ScheduleSettings
{
    /// <summary>Run by the rules below while the application is running.</summary>
    public bool Enabled { get; set; }

    /// <summary>Days of the week and times.</summary>
    public List<ScheduleRule> Rules { get; set; } = [];

    /// <summary>If a run was missed because the computer was off or asleep, run once at the next start.</summary>
    public bool RunMissedOnStartup { get; set; } = true;
}

/// <summary>A time of day on some days of the week, in local time.</summary>
public sealed class ScheduleRule
{
    /// <summary>Days the rule applies to.</summary>
    public List<DayOfWeek> Days { get; set; } = [.. Enum.GetValues<DayOfWeek>()];

    /// <summary>Local time, <c>HH:mm</c>.</summary>
    public string Time { get; set; } = "07:00";
}
