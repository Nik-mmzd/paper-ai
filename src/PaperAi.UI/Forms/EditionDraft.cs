using PaperAi.Core.Issues;
using PaperAi.Core.Settings;

namespace PaperAi.UI.Forms;

/// <summary>The tabs of an edition page.</summary>
public enum EditionTab
{
    /// <summary>Name, issue language and models.</summary>
    General,

    /// <summary>Which sources the edition reads; saved at once, not part of the draft.</summary>
    Sources,

    /// <summary>Rubrics, instructions, look and limits.</summary>
    Content,

    /// <summary>Schedule, files after each collection and printing.</summary>
    Schedule,
}

/// <summary>A plugin file format as the edition page edits it.</summary>
public sealed class FormatDraft(FileFormatChoice choice)
{
    /// <summary>The format.</summary>
    public FileFormatChoice Choice { get; } = choice;

    /// <summary>Write the format after each collection.</summary>
    public bool Enabled { get; set; }

    /// <summary>Folder; empty means the folder of the edition.</summary>
    public string Folder { get; set; } = "";
}

/// <summary>
/// The settings of one edition being edited on its page. The tabs "General", "Content" and "Schedule and output" show
/// parts of this one draft and are saved together, so a change of the issue language can replace the rubrics on
/// another tab before anything is saved.
/// </summary>
public sealed class EditionDraft
{
    private readonly Dictionary<EditionTab, string> _saved = [];

    private EditionDraft(string id) => Id = id;

    /// <summary>Id of the edition.</summary>
    public string Id { get; }

    // General.

    /// <summary>Name of the edition.</summary>
    public string Name { get; set; } = "";

    /// <summary>Issue language, a code when it is known.</summary>
    public string IssueLanguage { get; private set; } = "en";

    /// <summary>Model preset for reading posts; empty means the default of the program.</summary>
    public string AnalysisPresetId { get; set; } = "";

    /// <summary>Model preset for writing the issue; empty means the default of the program.</summary>
    public string CompositionPresetId { get; set; } = "";

    /// <summary>After the language changed: the parts that are not the defaults of the new language.</summary>
    public LanguageParts LanguageNotice { get; set; }

    // Content.

    /// <summary>Rubrics, one per line.</summary>
    public string Rubrics { get; set; } = "";

    /// <summary>Instructions for the editor.</summary>
    public string Instructions { get; set; } = "";

    /// <summary>Page look.</summary>
    public string Template { get; set; } = "";

    /// <summary>Paper size.</summary>
    public string PaperSize { get; set; } = "A4";

    /// <summary>Font size in percent.</summary>
    public int FontScale { get; set; } = 100;

    /// <summary>Publication names, one per line.</summary>
    public string PublicationNames { get; set; } = "";

    /// <summary>One name chosen once instead of a new one for each issue.</summary>
    public bool FixedName { get; private set; }

    /// <summary>The name chosen once.</summary>
    public string FixedPublication { get; private set; } = "";

    /// <summary>Posts to read from one source.</summary>
    public int PerSource { get; set; }

    /// <summary>Posts to read in one collection.</summary>
    public int PerRun { get; set; }

    /// <summary>News of one source in an issue; 0 is no limit.</summary>
    public int IssuePerSource { get; set; }

    /// <summary>News in an issue; 0 is no limit.</summary>
    public int IssueNews { get; set; }

    /// <summary>Characters of a text the model reads.</summary>
    public int TextChars { get; set; }

    /// <summary>Take posts not older than this, hours.</summary>
    public int Lookback { get; set; }

    /// <summary>Depth of reply chains.</summary>
    public int ThreadDepth { get; set; }

    /// <summary>Days the published news are remembered.</summary>
    public int MemoryDays { get; set; }

    // Schedule and output.

    /// <summary>Schedule.</summary>
    public ScheduleDraft Schedule { get; private set; } = new();

    /// <summary>Save PDF after each collection.</summary>
    public bool PdfEnabled { get; set; }

    /// <summary>PDF folder; empty means the folder of the edition.</summary>
    public string PdfFolder { get; set; } = "";

    /// <summary>Save Markdown after each collection.</summary>
    public bool MarkdownEnabled { get; set; }

    /// <summary>Markdown folder; empty means the folder of the edition.</summary>
    public string MarkdownFolder { get; set; } = "";

    /// <summary>File formats of the loaded plugins.</summary>
    public List<FormatDraft> Formats { get; private set; } = [];

    /// <summary>File name template.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Print issues collected on schedule.</summary>
    public bool PrintEnabled { get; set; }

    /// <summary>Printer; empty means the default one.</summary>
    public string PrinterName { get; set; } = "";

    /// <summary>Copies.</summary>
    public int Copies { get; set; } = 1;

    /// <summary>Print on both sides.</summary>
    public bool TwoSided { get; set; }

    /// <summary>Do not print issues longer than this.</summary>
    public int MaxPages { get; set; } = 8;

    /// <summary>There are unsaved changes on any tab.</summary>
    public bool IsDirty => IsTabDirty(EditionTab.General) || IsTabDirty(EditionTab.Content) || IsTabDirty(EditionTab.Schedule);

    /// <summary>Takes the edition as saved; <paramref name="formats"/> are the file formats plugins offer now.</summary>
    public static EditionDraft From(Edition edition, IReadOnlyList<FileFormatChoice> formats)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var d = new EditionDraft(edition.Id)
        {
            Name = edition.Name,
            IssueLanguage = edition.Content.IssueLanguage,
            AnalysisPresetId = edition.Models.AnalysisPresetId,
            CompositionPresetId = edition.Models.CompositionPresetId,
            Rubrics = TextLines.Join(edition.Content.Rubrics),
            Instructions = edition.Content.EditorialInstructions,
            Template = edition.Issue.Template,
            PaperSize = edition.Issue.PaperSize,
            FontScale = edition.Issue.FontScalePercent,
            PublicationNames = TextLines.Join(edition.Issue.PublicationNames),
            FixedName = edition.Issue.PublicationNameMode == PublicationNameMode.Fixed,
            FixedPublication = edition.Issue.FixedPublicationName,
        };

        var c = edition.Collection;
        d.PerSource = c.MaxItemsPerSource;
        d.PerRun = c.MaxItemsPerRun;
        d.IssuePerSource = c.IssueMaxPerSource;
        d.IssueNews = c.IssueMaxNews;
        d.TextChars = c.MaxTextChars;
        d.Lookback = c.LookbackHours;
        d.ThreadDepth = c.ThreadDepth;
        d.MemoryDays = c.DedupMemoryDays;

        var o = edition.Output;
        d.Schedule = ScheduleDraft.From(edition.Schedule);
        d.PdfEnabled = o.PdfEnabled;
        d.PdfFolder = o.PdfFolder;
        d.MarkdownEnabled = o.MarkdownEnabled;
        d.MarkdownFolder = o.MarkdownFolder;
        d.Formats = formats.Select(f =>
        {
            var stored = o.Formats.FirstOrDefault(s => string.Equals(s.Id, f.Id, StringComparison.OrdinalIgnoreCase));
            return new FormatDraft(f) { Enabled = stored?.Enabled ?? false, Folder = stored?.Folder ?? "" };
        }).ToList();
        d.FileName = o.FileNameTemplate;
        d.PrintEnabled = o.PrintEnabled;
        d.PrinterName = o.PrinterName;
        d.Copies = o.PrintCopies;
        d.TwoSided = o.PrintTwoSided;
        d.MaxPages = o.PrintMaxPages;
        d.MarkSaved();
        return d;
    }

    /// <summary>
    /// Writes the draft into the edition. With <paramref name="changedOnly"/> only the tabs with unsaved changes are
    /// written, so that what another window saved on the other tabs stays. The name is cleaned; check it is free before.
    /// </summary>
    public void ApplyTo(Edition edition, bool changedOnly = false)
    {
        ArgumentNullException.ThrowIfNull(edition);
        if (!changedOnly || IsTabDirty(EditionTab.General))
            ApplyGeneral(edition);
        if (!changedOnly || IsTabDirty(EditionTab.Content))
            ApplyContent(edition);
        if (!changedOnly || IsTabDirty(EditionTab.Schedule))
            ApplySchedule(edition);
    }

    private void ApplyGeneral(Edition edition)
    {
        edition.Name = EditionService.CleanName(Name);
        edition.Models.AnalysisPresetId = AnalysisPresetId;
        edition.Models.CompositionPresetId = CompositionPresetId;
        edition.Content.IssueLanguage = IssueLanguage;
    }

    private void ApplyContent(Edition edition)
    {
        edition.Content.Rubrics = TextLines.Split(Rubrics);
        edition.Content.EditorialInstructions = Instructions.Trim();
        edition.Issue.Template = Template;
        edition.Issue.PaperSize = PaperSize;
        edition.Issue.FontScalePercent = FontScale;
        edition.Issue.PublicationNames = TextLines.Split(PublicationNames);
        edition.Issue.PublicationNameMode = FixedName ? PublicationNameMode.Fixed : PublicationNameMode.EachIssue;
        edition.Issue.FixedPublicationName = FixedPublication;

        var c = edition.Collection;
        c.MaxItemsPerSource = PerSource;
        c.MaxItemsPerRun = PerRun;
        c.IssueMaxPerSource = IssuePerSource;
        c.IssueMaxNews = IssueNews;
        c.MaxTextChars = TextChars;
        c.LookbackHours = Lookback;
        c.ThreadDepth = ThreadDepth;
        c.DedupMemoryDays = MemoryDays;
    }

    private void ApplySchedule(Edition edition)
    {
        Schedule.ApplyTo(edition.Schedule);
        var o = edition.Output;
        o.PdfEnabled = PdfEnabled;
        o.PdfFolder = PdfFolder.Trim();
        o.MarkdownEnabled = MarkdownEnabled;
        o.MarkdownFolder = MarkdownFolder.Trim();
        // Formats of plugins that are not loaded now keep their settings.
        o.Formats = o.Formats.Where(f => !Formats.Any(d => string.Equals(d.Choice.Id, f.Id, StringComparison.OrdinalIgnoreCase)))
            .Concat(Formats.Select(d => new FormatOutputSettings { Id = d.Choice.Id, Enabled = d.Enabled, Folder = d.Folder.Trim() }))
            .ToList();
        o.FileNameTemplate = FileName.Trim();
        o.PrintEnabled = PrintEnabled;
        o.PrinterName = PrinterName;
        o.PrintCopies = Copies;
        o.PrintTwoSided = TwoSided;
        o.PrintMaxPages = MaxPages;
    }

    /// <summary>Whether the tab has unsaved changes.</summary>
    public bool IsTabDirty(EditionTab tab) => _saved.TryGetValue(tab, out var saved) && saved != Snapshot(tab);

    /// <summary>Takes the current values as saved.</summary>
    public void MarkSaved()
    {
        foreach (var tab in new[] { EditionTab.General, EditionTab.Content, EditionTab.Schedule })
            _saved[tab] = Snapshot(tab);
    }

    /// <summary>
    /// Changes the issue language. Rubrics, instructions and publication names that are still the defaults of the
    /// previous language become the defaults of the new one; the others are noted in <see cref="LanguageNotice"/>.
    /// </summary>
    public void SetIssueLanguage(string? value)
    {
        var previous = IssueLanguage;
        IssueLanguage = string.IsNullOrWhiteSpace(value) ? previous : IssueLanguages.Normalize(value);
        if (IssueLanguage == previous)
            return;
        ReplaceParts(Content().StillDefaultFor(previous));
        LanguageNotice = Content().NotDefaultFor(IssueLanguage);
    }

    /// <summary>The parts that differ from the defaults of the issue language.</summary>
    public LanguageParts NotDefault => Content().NotDefaultFor(IssueLanguage);

    /// <summary>Puts the defaults of the issue language into the given parts and leaves the others as they are.</summary>
    public void ReplaceParts(LanguageParts parts)
    {
        if (parts.HasFlag(LanguageParts.Rubrics))
            Rubrics = TextLines.Join(DefaultContent.Rubrics(IssueLanguage));
        if (parts.HasFlag(LanguageParts.Instructions))
            Instructions = DefaultContent.EditorialInstructions(IssueLanguage);
        if (parts.HasFlag(LanguageParts.PublicationNames))
        {
            PublicationNames = TextLines.Join(DefaultContent.PublicationNames(IssueLanguage));
            EnsureFixedName(force: false);
        }

        LanguageNotice &= ~parts;
    }

    /// <summary>Chooses between a new name for each issue and one name chosen once.</summary>
    public void SetNameMode(bool fixedName)
    {
        FixedName = fixedName;
        EnsureFixedName(force: false);
    }

    /// <summary>Picks another name among the publication names.</summary>
    public void PickAnotherName() => EnsureFixedName(force: true);

    /// <summary>Keeps the name chosen once in the list after the names were edited.</summary>
    public void OnNamesChanged() => EnsureFixedName(force: false);

    private LanguageContent Content() => new(TextLines.Split(Rubrics), Instructions, TextLines.Split(PublicationNames));

    /// <summary>Keeps the name chosen once in the list; <paramref name="force"/> picks a different one.</summary>
    private void EnsureFixedName(bool force)
    {
        var names = TextLines.Split(PublicationNames);
        if (!FixedName || names.Count == 0)
            return;
        if (!force && names.Contains(FixedPublication))
            return;
        var others = names.Where(n => n != FixedPublication).ToList();
        FixedPublication = others.Count > 0 ? others[Random.Shared.Next(others.Count)] : names[0];
    }

    private string Snapshot(EditionTab tab) => tab switch
    {
        EditionTab.General => string.Join('\u001e', EditionService.CleanName(Name), IssueLanguage, AnalysisPresetId, CompositionPresetId),
        EditionTab.Content => string.Join('\u001e',
            TextLines.Join(TextLines.Split(Rubrics)), Instructions.Trim(), Template, PaperSize, FontScale,
            TextLines.Join(TextLines.Split(PublicationNames)), FixedName, FixedPublication,
            PerSource, PerRun, IssuePerSource, IssueNews, TextChars, Lookback, ThreadDepth, MemoryDays),
        EditionTab.Schedule => string.Join('\u001e',
            Schedule.Snapshot(), PdfEnabled, PdfFolder.Trim(), MarkdownEnabled, MarkdownFolder.Trim(),
            string.Join('|', Formats.Select(f => $"{f.Enabled}:{f.Folder.Trim()}")), FileName.Trim(),
            PrintEnabled, PrinterName, Copies, TwoSided, MaxPages),
        _ => "",
    };
}
