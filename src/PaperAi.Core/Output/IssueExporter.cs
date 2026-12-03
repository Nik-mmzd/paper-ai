using PaperAi.Core.Issues;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Output;

/// <summary>
/// Actions on a finished issue from the interface: preview with any template, save PDF or Markdown.
/// None of them calls the model.
/// </summary>
public sealed class IssueExporter(
    IssueRepository issues,
    IIssueRenderer renderer,
    ISettingsStore settings,
    IAppPaths paths,
    TimeProvider time,
    IIssuePrinter? printer = null,
    IssueLayouts? layouts = null)
{
    /// <summary>Whether PDF can be produced here (not in the web mode).</summary>
    public bool CanSavePdf => printer is not null;

    /// <summary>Renders the issue with an HTML template and returns the file path.</summary>
    public async Task<string> RenderHtmlAsync(long issueId, string templateId, CancellationToken ct)
    {
        var issue = await LoadAsync(issueId, ct);
        return await renderer.RenderHtmlFileAsync(issue, issueId, templateId, settings.Get().Issue, ct);
    }

    /// <summary>Saves a PDF into the configured folder with the given template (or the default one) and remembers the path.</summary>
    public async Task<string> SavePdfAsync(long issueId, string? templateId, CancellationToken ct)
    {
        if (printer is null)
            throw new NotSupportedException("PDF printing is not available in this environment.");

        var s = settings.Get();
        var issue = await LoadAsync(issueId, ct);
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, templateId ?? s.Issue.Template, s.Issue, ct);
        var folder = OutputFiles.ResolveFolder(s.Output.PdfFolder, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(s.Output.FileNameTemplate, issue, issueId, time), ".pdf");
        await printer.PrintToPdfAsync(html, target, s.Issue.PaperSize, ct);
        await issues.SetOutputPathsAsync(issueId, target, null, ct);
        return target;
    }

    /// <summary>Whether issues can be sent to a printer here.</summary>
    public bool CanPrint => printer is not null;

    /// <summary>Installed printers; empty where printing is not available.</summary>
    public Task<PrinterList> GetPrintersAsync(CancellationToken ct) =>
        printer is null ? Task.FromResult(PrinterList.Empty) : printer.GetPrintersAsync(ct);

    /// <summary>Prints the issue with the given template. The page limit does not apply: the user asked for it.</summary>
    /// <exception cref="PrinterUnavailableException">The printer does not exist or is offline.</exception>
    public async Task<PrintResult> PrintAsync(long issueId, string? templateId, string? printerName, int copies, bool twoSided, CancellationToken ct)
    {
        if (printer is null)
            throw new NotSupportedException("Printing is not available in this environment.");

        var s = settings.Get();
        var issue = await LoadAsync(issueId, ct);
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, templateId ?? s.Issue.Template, s.Issue, ct);
        return await printer.PrintAsync(html, new PrintRequest(s.Issue.PaperSize, printerName, Math.Clamp(copies, 1, 99), twoSided, null), ct);
    }

    /// <summary>Saves Markdown into the configured folder and remembers the path.</summary>
    public async Task<string> SaveMarkdownAsync(long issueId, CancellationToken ct)
    {
        var s = settings.Get();
        var issue = await LoadAsync(issueId, ct);
        var text = await renderer.RenderTextAsync(issue, issueId, MarkdownFolderOutput.TemplateId, s.Issue, ct);
        var folder = OutputFiles.ResolveFolder(s.Output.MarkdownFolder, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(s.Output.FileNameTemplate, issue, issueId, time), ".md");
        await File.WriteAllTextAsync(target, text, ct);
        await issues.SetOutputPathsAsync(issueId, null, target, ct);
        return target;
    }

    /// <summary>
    /// Saves the issue in a file format of a presentation plugin, into the folder configured for that format (or the
    /// default output folder), and returns the path.
    /// </summary>
    public async Task<string> SaveFormatAsync(long issueId, string formatId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        var s = settings.Get();
        var issue = await LoadAsync(issueId, ct);
        var configured = s.Output.Formats.FirstOrDefault(f => string.Equals(f.Id, formatId, StringComparison.OrdinalIgnoreCase));
        var folder = OutputFiles.ResolveFolder(configured?.Folder ?? "", paths);
        return await layouts.ExportAsync(issue, issueId, formatId, folder,
            OutputFiles.BuildName(s.Output.FileNameTemplate, issue, issueId, time), s.Issue, ct);
    }

    private async Task<IssueData> LoadAsync(long issueId, CancellationToken ct) =>
        await issues.GetDataAsync(issueId, ct) ?? throw new KeyNotFoundException($"Issue {issueId} does not exist.");
}
