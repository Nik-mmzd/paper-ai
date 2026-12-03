namespace PaperAi.Plugins;

/// <summary>
/// Presents issues in new ways: page layouts and file formats. A layout is an HTML page that Paper AI shows in the
/// preview, prints and saves as PDF, like its own "newspaper" and "digest"; a layout that needs no code is simpler as
/// a template folder (see the templates next to the program). A file format is a document to save, for example for a
/// word processor or a desktop publishing program. A plugin may offer either or both.
/// </summary>
public interface IPresentationPlugin : IPlugin
{
    /// <summary>The layouts the plugin offers; the user picks one in the settings or in the preview.</summary>
    IReadOnlyList<IssueLayout> Layouts => [];

    /// <summary>
    /// Writes the page of the issue into <see cref="RenderRequest.OutputDirectory"/> and returns the file name of the
    /// page inside it. The folder is empty and belongs to this issue and layout: styles, fonts and pictures go next to
    /// the page and are referenced by relative paths. The page must not need the network.
    /// </summary>
    Task<string> RenderAsync(IssueDocument issue, RenderRequest request, CancellationToken ct) =>
        throw new NotSupportedException("This plugin offers no page layouts.");

    /// <summary>The file formats the plugin can save issues in.</summary>
    IReadOnlyList<IssueFileFormat> FileFormats => [];

    /// <summary>
    /// Writes the issue as one file of the format into <see cref="ExportRequest.OutputDirectory"/> (an empty folder of
    /// its own) and returns the file name. Paper AI then moves the file where the user wants it, under the name the
    /// user configured and with <see cref="IssueFileFormat.Extension"/>.
    /// </summary>
    Task<string> ExportAsync(IssueDocument issue, ExportRequest request, CancellationToken ct) =>
        throw new NotSupportedException("This plugin offers no file formats.");
}

/// <summary>A file format a presentation plugin can save issues in.</summary>
/// <param name="Id">Identifier within the plugin; stored in the settings, so keep it stable.</param>
/// <param name="Name">Display name, for example "Word document".</param>
/// <param name="Extension">File extension with the dot, for example <c>.docx</c>.</param>
public sealed record IssueFileFormat(string Id, LocalizedText Name, string Extension);

/// <summary>What to export.</summary>
/// <param name="FormatId">One of <see cref="IPresentationPlugin.FileFormats"/>.</param>
/// <param name="OutputDirectory">Empty folder for the file.</param>
/// <param name="PaperSize">Paper chosen in the settings: <c>A4</c>, <c>A5</c> or <c>Letter</c>.</param>
/// <param name="FontScalePercent">Font size chosen in the settings, relative to the format's default.</param>
public sealed record ExportRequest(string FormatId, string OutputDirectory, string PaperSize, int FontScalePercent);

/// <summary>A layout a presentation plugin offers.</summary>
/// <param name="Id">Identifier within the plugin; stored in the settings, so keep it stable.</param>
/// <param name="Name">Display name.</param>
public sealed record IssueLayout(string Id, LocalizedText Name);

/// <summary>What to render.</summary>
/// <param name="LayoutId">One of <see cref="IPresentationPlugin.Layouts"/>.</param>
/// <param name="OutputDirectory">Empty folder for the page and its files.</param>
/// <param name="PaperSize">Paper chosen in the settings: <c>A4</c>, <c>A5</c> or <c>Letter</c>.</param>
/// <param name="FontScalePercent">Font size chosen in the settings, relative to the layout's default.</param>
public sealed record RenderRequest(string LayoutId, string OutputDirectory, string PaperSize, int FontScalePercent);

/// <summary>An issue as presentation plugins see it. Texts are plain, not escaped for any format.</summary>
/// <param name="Number">Issue number; issues of each edition are numbered on their own.</param>
/// <param name="Publication">Publication name for the masthead.</param>
/// <param name="Language">Issue language code, for example <c>ru</c>.</param>
/// <param name="CreatedAt">When the issue was made.</param>
/// <param name="PeriodFrom">Start of the period the news come from.</param>
/// <param name="PeriodTo">End of the period.</param>
/// <param name="Lead">The top story, if any.</param>
/// <param name="Rubrics">The other notes by rubric, in the order of the settings.</param>
public sealed record IssueDocument(
    long Number,
    string Publication,
    string Language,
    DateTimeOffset CreatedAt,
    DateTimeOffset PeriodFrom,
    DateTimeOffset PeriodTo,
    IssueArticle? Lead,
    IReadOnlyList<IssueRubric> Rubrics)
{
    /// <summary>The model that wrote the notes, for the imprint.</summary>
    public string? EditorModel { get; init; }
}

/// <summary>A rubric with its notes, the most important first.</summary>
/// <param name="Title">Rubric name in the issue language.</param>
/// <param name="Articles">Notes.</param>
public sealed record IssueRubric(string Title, IReadOnlyList<IssueArticle> Articles);

/// <summary>A note of the issue.</summary>
/// <param name="Rubric">Name of its rubric in the issue language.</param>
/// <param name="Title">Headline.</param>
/// <param name="Text">Text; paragraphs are separated by blank lines.</param>
/// <param name="Importance">1 (minor) to 5 (major event of the day).</param>
/// <param name="Sources">Posts the note is based on.</param>
public sealed record IssueArticle(string Rubric, string Title, string Text, int Importance, IReadOnlyList<IssueSourceLink> Sources);

/// <summary>A post a note is based on.</summary>
/// <param name="Name">Name of the source.</param>
/// <param name="Url">Address of the post or article, if any.</param>
/// <param name="Title">Title of the post, if any.</param>
/// <param name="PublishedAt">When the post was published.</param>
public sealed record IssueSourceLink(string Name, string? Url, string? Title, DateTimeOffset PublishedAt);
