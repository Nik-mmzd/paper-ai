using System.Globalization;
using System.Text.RegularExpressions;
using PaperAi.Core.Issues;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Output;

/// <summary>Prints rendered issues. The Windows implementation uses a hidden WebView2.</summary>
public interface IIssuePrinter
{
    /// <summary>Saves the HTML file as PDF.</summary>
    /// <param name="htmlPath">Rendered issue; template assets lie next to it.</param>
    /// <param name="pdfPath">Target file; overwritten.</param>
    /// <param name="paperSize"><c>A4</c>, <c>A5</c> or <c>Letter</c>.</param>
    /// <param name="ct">Cancellation.</param>
    Task PrintToPdfAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct);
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
public sealed record OutputResult(string OutputId, string? Path, string? Error);

/// <summary>PDF into a folder; needs an <see cref="IIssuePrinter"/>.</summary>
public sealed class PdfFolderOutput(IIssueRenderer renderer, IIssuePrinter printer, IAppPaths paths, TimeProvider time) : IIssueOutput
{
    public string Id => "pdf";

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

    public string Id => "markdown";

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
