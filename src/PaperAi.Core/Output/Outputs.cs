using System.Globalization;
using System.Text.RegularExpressions;
using PaperAi.Core.Issues;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Output;

/// <summary>Prints rendered issues to PDF and to printers. The Windows implementation uses a hidden WebView2.</summary>
public interface IIssuePrinter
{
    /// <summary>Saves the HTML file as PDF.</summary>
    /// <param name="htmlPath">Rendered issue; template assets lie next to it.</param>
    /// <param name="pdfPath">Target file; overwritten.</param>
    /// <param name="paperSize"><c>A4</c>, <c>A5</c> or <c>Letter</c>.</param>
    /// <param name="ct">Cancellation.</param>
    Task PrintToPdfAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct);

    /// <summary>
    /// Sends the HTML file to a printer. Counts the pages first; when they exceed
    /// <see cref="PrintRequest.MaxPages"/>, nothing is printed and <see cref="PrintResult.Printed"/> is <c>false</c>.
    /// </summary>
    /// <exception cref="PrinterUnavailableException">The printer does not exist or is offline.</exception>
    Task<PrintResult> PrintAsync(string htmlPath, PrintRequest request, CancellationToken ct);

    /// <summary>Installed printers and the default one.</summary>
    Task<PrinterList> GetPrintersAsync(CancellationToken ct);
}

/// <summary>What and how to print.</summary>
/// <param name="PaperSize"><c>A4</c>, <c>A5</c> or <c>Letter</c>.</param>
/// <param name="PrinterName">Printer; empty or <c>null</c> means the default printer.</param>
/// <param name="Copies">Number of copies.</param>
/// <param name="TwoSided">Print on both sides (long edge).</param>
/// <param name="MaxPages">Safety limit; <c>null</c> means none.</param>
public sealed record PrintRequest(string PaperSize, string? PrinterName, int Copies, bool TwoSided, int? MaxPages);

/// <summary>Result of printing.</summary>
/// <param name="Printed">The job went to the printer.</param>
/// <param name="Pages">Pages of one copy.</param>
/// <param name="PrinterName">The printer used or meant.</param>
public sealed record PrintResult(bool Printed, int Pages, string PrinterName);

/// <summary>Printers known to the system.</summary>
/// <param name="Names">Printer names in display order.</param>
/// <param name="DefaultName">The default printer, if any.</param>
public sealed record PrinterList(IReadOnlyList<string> Names, string? DefaultName)
{
    /// <summary>No printers.</summary>
    public static PrinterList Empty { get; } = new([], null);
}

/// <summary>The printer does not exist, is offline or reports an error.</summary>
public sealed class PrinterUnavailableException(string printerName)
    : InvalidOperationException($"The printer \"{printerName}\" is not available.")
{
    /// <summary>The printer.</summary>
    public string PrinterName { get; } = printerName;
}

/// <summary>An issue had more pages than the print limit allows, so it was not printed.</summary>
public sealed class PageLimitExceededException(int pages, int limit, string printerName)
    : InvalidOperationException($"The issue has {pages} pages, more than the print limit of {limit}; it was not printed.")
{
    /// <summary>Pages of the issue.</summary>
    public int Pages { get; } = pages;

    /// <summary>The limit from the settings.</summary>
    public int Limit { get; } = limit;

    /// <summary>The printer that was not used.</summary>
    public string PrinterName { get; } = printerName;
}

/// <summary>A destination for finished issues.</summary>
public interface IIssueOutput
{
    /// <summary>Stable identifier: <c>pdf</c>, <c>markdown</c>.</summary>
    string Id { get; }

    /// <summary>Whether the output is on for this run.</summary>
    bool IsEnabled(AppSettings settings, RunTrigger trigger);

    /// <summary>Writes the issue and returns the file path.</summary>
    Task<string> WriteAsync(long issueId, IssueData issue, AppSettings settings, CancellationToken ct);
}

/// <summary>Result of one output.</summary>
/// <param name="OutputId">Which output.</param>
/// <param name="Path">The written file, or the printer for the print output.</param>
/// <param name="Error">Why the output failed; <c>null</c> on success.</param>
public sealed record OutputResult(string OutputId, string? Path, string? Error)
{
    /// <summary>The print output skipped an issue with this many pages...</summary>
    public int? Pages { get; init; }

    /// <summary>...because the limit is this.</summary>
    public int? PageLimit { get; init; }

    /// <summary>The printer was not available.</summary>
    public bool PrinterUnavailable { get; init; }

    /// <summary>The result of an output that threw.</summary>
    public static OutputResult Failed(string outputId, Exception e) => e switch
    {
        PageLimitExceededException limit => new(outputId, limit.PrinterName, e.Message) { Pages = limit.Pages, PageLimit = limit.Limit },
        PrinterUnavailableException printer => new(outputId, printer.PrinterName, e.Message) { PrinterUnavailable = true },
        _ => new(outputId, null, e.Message),
    };
}

/// <summary>Identifiers of the built-in outputs.</summary>
public static class OutputIds
{
    public const string Pdf = "pdf";
    public const string Markdown = "markdown";
    public const string Print = "print";
    public const string Formats = "formats";
}

/// <summary>PDF into a folder; needs an <see cref="IIssuePrinter"/>.</summary>
public sealed class PdfFolderOutput(IIssueRenderer renderer, IIssuePrinter printer, IAppPaths paths, TimeProvider time) : IIssueOutput
{
    public string Id => OutputIds.Pdf;

    public bool IsEnabled(AppSettings settings, RunTrigger trigger) => settings.Output.PdfEnabled;

    public async Task<string> WriteAsync(long issueId, IssueData issue, AppSettings settings, CancellationToken ct)
    {
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, settings.Issue.Template, settings.Issue, ct);
        var folder = OutputFiles.ResolveFolder(settings.Output.PdfFolder, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(settings.Output.FileNameTemplate, issue, issueId, time), ".pdf");
        await printer.PrintToPdfAsync(html, target, settings.Issue.PaperSize, ct);
        return target;
    }
}

/// <summary>Markdown into a folder.</summary>
public sealed class MarkdownFolderOutput(IIssueRenderer renderer, IAppPaths paths, TimeProvider time) : IIssueOutput
{
    /// <summary>Template used for Markdown.</summary>
    public const string TemplateId = "markdown";

    public string Id => OutputIds.Markdown;

    public bool IsEnabled(AppSettings settings, RunTrigger trigger) => settings.Output.MarkdownEnabled;

    public async Task<string> WriteAsync(long issueId, IssueData issue, AppSettings settings, CancellationToken ct)
    {
        var text = await renderer.RenderTextAsync(issue, issueId, TemplateId, settings.Issue, ct);
        var folder = OutputFiles.ResolveFolder(settings.Output.MarkdownFolder, paths);
        var target = OutputFiles.UniquePath(folder, OutputFiles.BuildName(settings.Output.FileNameTemplate, issue, issueId, time), ".md");
        await File.WriteAllTextAsync(target, text, ct);
        return target;
    }
}

/// <summary>
/// Printing on paper. Works only for runs that nobody watches: the built-in schedule and <c>--run</c>, which
/// external schedulers start. "Collect now" in the window never prints by itself.
/// </summary>
/// <summary>Files in the formats of presentation plugins, each into its folder.</summary>
public sealed class PluginFormatsOutput(IssueLayouts layouts, IAppPaths paths, TimeProvider time) : IIssueOutput
{
    public string Id => OutputIds.Formats;

    public bool IsEnabled(AppSettings settings, RunTrigger trigger) => settings.Output.Formats.Any(f => f.Enabled);

    /// <summary>Writes every enabled format; one that fails does not stop the others. Returns the first file.</summary>
    public async Task<string> WriteAsync(long issueId, IssueData issue, AppSettings settings, CancellationToken ct)
    {
        var written = new List<string>();
        var errors = new List<string>();
        var name = OutputFiles.BuildName(settings.Output.FileNameTemplate, issue, issueId, time);
        foreach (var format in settings.Output.Formats.Where(f => f.Enabled))
        {
            try
            {
                written.Add(await layouts.ExportAsync(issue, issueId, format.Id, OutputFiles.ResolveFolder(format.Folder, paths), name, settings.Issue, ct));
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors.Add($"{format.Id}: {e.Message}");
            }
        }

        if (errors.Count > 0)
            throw new InvalidOperationException(string.Join("; ", errors));
        return written.FirstOrDefault() ?? "";
    }
}

public sealed class PrinterOutput(IIssueRenderer renderer, IIssuePrinter printer) : IIssueOutput
{
    public string Id => OutputIds.Print;

    public bool IsEnabled(AppSettings settings, RunTrigger trigger) =>
        settings.Output.PrintEnabled && trigger is RunTrigger.Scheduled or RunTrigger.CommandLine;

    /// <summary>Prints and returns the printer name.</summary>
    /// <exception cref="PageLimitExceededException">The issue is longer than the limit; it was not printed.</exception>
    public async Task<string> WriteAsync(long issueId, IssueData issue, AppSettings settings, CancellationToken ct)
    {
        var html = await renderer.RenderHtmlFileAsync(issue, issueId, settings.Issue.Template, settings.Issue, ct);
        var o = settings.Output;
        var result = await printer.PrintAsync(html, new PrintRequest(settings.Issue.PaperSize, o.PrinterName, o.PrintCopies, o.PrintTwoSided, o.PrintMaxPages), ct);
        if (!result.Printed)
            throw new PageLimitExceededException(result.Pages, o.PrintMaxPages, result.PrinterName);
        return result.PrinterName;
    }
}

/// <summary>File naming for outputs.</summary>
public static partial class OutputFiles
{
    /// <summary>The configured folder, or the default output folder when empty. Created if missing.</summary>
    public static string ResolveFolder(string configured, IAppPaths paths)
    {
        var folder = string.IsNullOrWhiteSpace(configured) ? paths.DefaultOutputDirectory : Environment.ExpandEnvironmentVariables(configured);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Expands <c>{publication}</c>, <c>{id}</c>, <c>{date}</c> and <c>{date:format}</c> (local time) and removes
    /// characters not allowed in file names.
    /// </summary>
    public static string BuildName(string template, IssueData issue, long issueId, TimeProvider time)
    {
        var local = TimeZoneInfo.ConvertTime(issue.CreatedAt, time.LocalTimeZone);
        var name = Placeholder().Replace(template, m =>
        {
            var key = m.Groups[1].Value.ToLowerInvariant();
            var format = m.Groups[2].Success ? m.Groups[2].Value : null;
            return key switch
            {
                "publication" => issue.PublicationName,
                "id" => issueId.ToString(CultureInfo.InvariantCulture),
                "date" => local.ToString(format ?? "yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => m.Value,
            };
        });

        var invalid = Path.GetInvalidFileNameChars().Concat([':', '*', '?', '"', '<', '>', '|', '/', '\\']).ToHashSet();
        name = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(name) ? $"issue-{issueId}" : name;
    }

    /// <summary>A path in the folder that does not overwrite an existing file: <c>name.pdf</c>, <c>name (2).pdf</c>...</summary>
    public static string UniquePath(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}){extension}");
        return path;
    }

    [GeneratedRegex(@"\{(\w+)(?::([^}]+))?\}")]
    private static partial Regex Placeholder();
}
