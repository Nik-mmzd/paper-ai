using Microsoft.Extensions.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Plugins;

namespace PaperAi.Core.Issues;

/// <summary>A way to show an issue as a page: a template folder or a layout of a presentation plugin.</summary>
/// <param name="Id">What the settings store: the template folder name, or <c>plugin:layout</c>.</param>
/// <param name="Name">Display name.</param>
/// <param name="PluginId">The presentation plugin, or <c>null</c> for a template folder.</param>
public sealed record PageLayout(string Id, LocalizedText Name, string? PluginId);

/// <summary>A file format of a presentation plugin.</summary>
/// <param name="Id">What the settings store: <c>plugin:format</c>.</param>
/// <param name="Name">Display name.</param>
/// <param name="Extension">File extension with the dot.</param>
/// <param name="PluginId">The plugin.</param>
public sealed record FileFormatChoice(string Id, LocalizedText Name, string Extension, string PluginId);

/// <summary>
/// Page layouts for the preview, PDF and printing: HTML template folders and layouts of presentation plugins.
/// A plugin layout is stored as <c>&lt;plugin id&gt;:&lt;layout id&gt;</c>; a colon cannot appear in a folder name,
/// so the two never clash.
/// </summary>
public sealed class IssueLayouts(TemplateCatalog templates, ISourceCatalog plugins, IAppPaths paths, ILogger<IssueLayouts> logger)
{
    private const char Separator = ':';

    /// <summary>Whether the id names a plugin layout.</summary>
    public static bool IsPluginLayout(string id) => id.Contains(Separator, StringComparison.Ordinal);

    /// <summary>The stored id of a plugin layout.</summary>
    public static string PluginLayoutId(string pluginId, string layoutId) => pluginId + Separator + layoutId;

    /// <summary>All page layouts: template folders first, then plugin layouts in plugin order.</summary>
    public async Task<IReadOnlyList<PageLayout>> ListAsync(CancellationToken ct)
    {
        var result = templates.List()
            .Where(t => t.Format == TemplateFormat.Html)
            .Select(t => new PageLayout(t.Id, t.Name, null))
            .ToList();
        await plugins.InitializeAsync(ct);
        foreach (var plugin in plugins.PresentationPlugins)
        {
            IReadOnlyList<IssueLayout> layouts;
            try
            {
                layouts = plugin.Layouts;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Presentation plugin {PluginId} could not list its layouts", plugin.Info.Id);
                continue;
            }

            result.AddRange(layouts
                .Where(l => !string.IsNullOrWhiteSpace(l.Id))
                .Select(l => new PageLayout(PluginLayoutId(plugin.Info.Id, l.Id), l.Name, plugin.Info.Id)));
        }

        return result;
    }

    /// <summary>File formats of all presentation plugins, in plugin order.</summary>
    public async Task<IReadOnlyList<FileFormatChoice>> ListFileFormatsAsync(CancellationToken ct)
    {
        await plugins.InitializeAsync(ct);
        var result = new List<FileFormatChoice>();
        foreach (var plugin in plugins.PresentationPlugins)
        {
            try
            {
                result.AddRange(plugin.FileFormats
                    .Where(f => !string.IsNullOrWhiteSpace(f.Id))
                    .Select(f => new FileFormatChoice(PluginLayoutId(plugin.Info.Id, f.Id), f.Name, CleanExtension(f.Extension), plugin.Info.Id)));
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Presentation plugin {PluginId} could not list its file formats", plugin.Info.Id);
            }
        }

        return result;
    }

    /// <summary>
    /// Saves the issue in a plugin file format as <c>&lt;folder&gt;\&lt;name&gt;&lt;extension&gt;</c> (a free name if that one
    /// is taken) and returns the full path. The plugin writes into a folder of its own; only its file is moved.
    /// </summary>
    /// <exception cref="TemplateNotFoundException">The plugin or the format is not there.</exception>
    /// <exception cref="TemplateRenderException">The plugin failed or did not write the file it named.</exception>
    public async Task<string> ExportAsync(
        IssueData issue, long issueId, string formatId, string folder, string name, IssueSettings layout, CancellationToken ct)
    {
        var parts = formatId.Split(Separator, 2);
        await plugins.InitializeAsync(ct);
        var plugin = plugins.PresentationPlugins.FirstOrDefault(p => string.Equals(p.Info.Id, parts[0], StringComparison.OrdinalIgnoreCase))
                     ?? throw new TemplateNotFoundException(formatId, $"Presentation plugin {parts[0]} is not installed.");
        var format = parts.Length == 2 ? plugin.FileFormats.FirstOrDefault(f => f.Id == parts[1]) : null;
        if (format is null)
            throw new TemplateNotFoundException(formatId, $"Plugin {parts[0]} has no file format {(parts.Length == 2 ? parts[1] : "")}.");

        var work = Path.Combine(paths.RenderDirectory, "exports", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string fileName;
            try
            {
                fileName = await plugin.ExportAsync(ToDocument(issue, issueId),
                    new ExportRequest(format.Id, work, layout.PaperSize, layout.FontScalePercent), ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                throw new TemplateRenderException(formatId, $"Plugin {parts[0]} could not save the issue: {e.Message}", e);
            }

            var file = string.IsNullOrWhiteSpace(fileName) ? "" : Path.GetFullPath(Path.Combine(work, fileName));
            if (!file.StartsWith(Path.GetFullPath(work) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                throw new TemplateRenderException(formatId, $"Plugin {parts[0]} did not write the file it named ({fileName}).");

            Directory.CreateDirectory(folder);
            var target = Output.OutputFiles.UniquePath(folder, name, CleanExtension(format.Extension, Path.GetExtension(file)));
            File.Move(file, target);
            return target;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException e)
            {
                logger.LogDebug(e, "Could not remove the export folder {Folder}", work);
            }
        }
    }

    /// <summary>
    /// Renders a plugin layout into its own folder under the render folder and returns the full path of the page.
    /// </summary>
    /// <exception cref="TemplateNotFoundException">The plugin or the layout is not there (for example, the plugin was removed).</exception>
    /// <exception cref="TemplateRenderException">The plugin failed or did not write the page it named.</exception>
    public async Task<string> RenderAsync(IssueData issue, long issueId, string id, IssueSettings layout, CancellationToken ct)
    {
        var parts = id.Split(Separator, 2);
        await plugins.InitializeAsync(ct);
        var plugin = plugins.PresentationPlugins.FirstOrDefault(p => string.Equals(p.Info.Id, parts[0], StringComparison.OrdinalIgnoreCase))
                     ?? throw new TemplateNotFoundException(id, $"Presentation plugin {parts[0]} is not installed.");
        if (!plugin.Layouts.Any(l => l.Id == parts[1]))
            throw new TemplateNotFoundException(id, $"Plugin {parts[0]} has no layout {parts[1]}.");

        var folder = Path.GetFullPath(Path.Combine(paths.RenderDirectory, "plugins", Safe(parts[0]), Safe(parts[1]), $"issue-{issueId}"));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);

        string fileName;
        try
        {
            fileName = await plugin.RenderAsync(ToDocument(issue, issueId),
                new RenderRequest(parts[1], folder, layout.PaperSize, layout.FontScalePercent), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new TemplateRenderException(id, $"Plugin {parts[0]} could not lay out the issue: {e.Message}", e);
        }

        var page = string.IsNullOrWhiteSpace(fileName) ? "" : Path.GetFullPath(Path.Combine(folder, fileName));
        if (!page.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(page))
            throw new TemplateRenderException(id, $"Plugin {parts[0]} did not write the page it named ({fileName}).");
        return page;
    }

    /// <summary>The issue as the plugin contract describes it.</summary>
    public static IssueDocument ToDocument(IssueData issue, long issueId)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return new IssueDocument(issue.Number ?? issueId, issue.PublicationName, issue.Language, issue.CreatedAt, issue.PeriodFrom, issue.PeriodTo,
            issue.Lead is { } lead ? ToArticle(lead) : null,
            issue.Sections.Select(s => new IssueRubric(s.Rubric, s.Notes.Select(ToArticle).ToList())).ToList())
        {
            EditorModel = issue.EditorModel,
        };
    }

    private static IssueArticle ToArticle(IssueNote note) =>
        new(note.Rubric, note.Title, note.Text, note.Importance,
            note.Sources.Select(s => new IssueSourceLink(s.SourceName, s.Url, s.Title, s.PublishedAt)).ToList());

    /// <summary>A file extension safe to use: letters and digits after a dot, possibly in parts (<c>.cards.txt</c>).</summary>
    internal static string CleanExtension(string? extension, string? fallback = null)
    {
        static bool Valid(string? e) =>
            e is { Length: > 1 and <= 20 } && e[0] == '.' && e[1..].Split('.').All(part => part.Length > 0 && part.All(char.IsAsciiLetterOrDigit));
        return Valid(extension) ? extension!.ToLowerInvariant() : Valid(fallback) ? fallback!.ToLowerInvariant() : ".bin";
    }

    private static string Safe(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_')).Trim('.') is { Length: > 0 } safe ? safe : "_";
}
