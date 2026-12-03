using PaperAi.Core.Issues;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Output;

/// <summary>
/// Actions on a finished issue from the interface: preview with any template, save PDF or Markdown. The look, the
/// folders and the file names come from the edition of the issue. None of them calls the model.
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
        var (issue, edition) = await LoadAsync(issueId, ct);
        return await renderer.RenderHtmlFileAsync(issue, issueId, templateId, edition.Issue, ct);
    }

    /// <summary>Saves a PDF into the configured folder with the given template (or the default one) and remembers the path.</summary>
    public async Task<string> SavePdfAsync(long issueId, string? templateId, CancellationToken ct)
    {
        if (printer is null)
            throw new NotSupportedException("PDF printing is not available in this environment.");

        var (issue, edition) = await LoadAsync(issueId, ct);
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, templateId ?? edition.Issue.Template, edition.Issue, ct);
        var folder = OutputFiles.ResolveFolder(edition.Output.PdfFolder, edition, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(edition.Output.FileNameTemplate, issue, issueId, edition, time), ".pdf");
        await printer.PrintToPdfAsync(html, target, edition.Issue.PaperSize, ct);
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

        var (issue, edition) = await LoadAsync(issueId, ct);
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, templateId ?? edition.Issue.Template, edition.Issue, ct);
        return await printer.PrintAsync(html, new PrintRequest(edition.Issue.PaperSize, printerName, Math.Clamp(copies, 1, 99), twoSided, null), ct);
    }

    /// <summary>Saves Markdown into the configured folder and remembers the path.</summary>
    public async Task<string> SaveMarkdownAsync(long issueId, CancellationToken ct)
    {
        var (issue, edition) = await LoadAsync(issueId, ct);
        var text = await renderer.RenderTextAsync(issue, issueId, MarkdownFolderOutput.TemplateId, edition.Issue, ct);
        var folder = OutputFiles.ResolveFolder(edition.Output.MarkdownFolder, edition, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(edition.Output.FileNameTemplate, issue, issueId, edition, time), ".md");
        await File.WriteAllTextAsync(target, text, ct);
        await issues.SetOutputPathsAsync(issueId, null, target, ct);
        return target;
    }

    /// <summary>
    /// Saves the issue in a file format of a presentation plugin, into the folder configured for that format (or the
    /// default folder of the edition), and returns the path.
    /// </summary>
    public async Task<string> SaveFormatAsync(long issueId, string formatId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        var (issue, edition) = await LoadAsync(issueId, ct);
        var configured = edition.Output.Formats.FirstOrDefault(f => string.Equals(f.Id, formatId, StringComparison.OrdinalIgnoreCase));
        var folder = OutputFiles.ResolveFolder(configured?.Folder ?? "", edition, paths);
        return await layouts.ExportAsync(issue, issueId, formatId, folder,
            OutputFiles.BuildName(edition.Output.FileNameTemplate, issue, issueId, edition, time), edition.Issue, ct);
    }

    /// <summary>The settings of the issue's edition; of the first edition when the issue's one is gone.</summary>
    public async Task<Edition> GetEditionAsync(long issueId, CancellationToken ct)
    {
        var summary = await issues.GetSummaryAsync(issueId, ct);
        return settings.Get().EditionOrFirst(summary?.EditionId);
    }

    private async Task<(IssueData Issue, Edition Edition)> LoadAsync(long issueId, CancellationToken ct)
    {
        var issue = await issues.GetDataAsync(issueId, ct) ?? throw new KeyNotFoundException($"Issue {issueId} does not exist.");
        return (issue, await GetEditionAsync(issueId, ct));
    }
}
