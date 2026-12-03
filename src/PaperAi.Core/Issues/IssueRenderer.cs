using System.Text;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using Scriban;
using Scriban.Syntax;

namespace PaperAi.Core.Issues;

/// <summary>Renders issues with Scriban templates from <see cref="TemplateCatalog"/>.</summary>
public sealed class IssueRenderer : IIssueRenderer
{
    /// <summary>Iterations allowed across nested loops of one render.</summary>
    internal const int LoopLimit = 100_000;

    /// <summary>Nesting depth of template function calls.</summary>
    internal const int RecursionLimit = 64;

    /// <summary>Largest output a template may produce, in characters.</summary>
    internal const int OutputLimit = 32 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IAppPaths _paths;
    private readonly TemplateCatalog _catalog;
    private readonly TimeProvider _time;
    private readonly ILogger<IssueRenderer> _logger;
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    /// <summary>Creates a renderer.</summary>
    private readonly IssueLayouts? _layouts;

    public IssueRenderer(IAppPaths paths, TemplateCatalog catalog, TimeProvider time, ILogger<IssueRenderer> logger,
        IssueLayouts? layouts = null)
    {
        _paths = paths;
        _catalog = catalog;
        _time = time;
        _logger = logger;
        _layouts = layouts;
    }

    /// <inheritdoc />
    public async Task<string> RenderTextAsync(
        IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct)
    {
        var template = _catalog.Get(templateId);
        return await RenderAsync(template, issue, issueId, layout, ct);
    }

    /// <inheritdoc />
    public async Task<string> RenderHtmlFileAsync(
        IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct)
    {
        if (IssueLayouts.IsPluginLayout(templateId))
        {
            if (_layouts is null)
                throw new TemplateNotFoundException(templateId, $"Layout {templateId} needs plugins, which are not available here.");
            await _fileLock.WaitAsync(ct);
            try
            {
                return await _layouts.RenderAsync(issue, issueId, templateId, layout, ct);
            }
            finally
            {
                _fileLock.Release();
            }
        }

        var template = _catalog.Get(templateId);
        if (template.Format != TemplateFormat.Html)
            throw new InvalidOperationException($"Template '{template.Id}' produces {template.Format}, not HTML.");

        var html = await RenderAsync(template, issue, issueId, layout, ct);

        var folder = Path.Combine(_paths.RenderDirectory, template.Id);
        var path = Path.Combine(folder, $"issue-{issueId}.html");

        await _fileLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(folder);
            SyncAssets(template, folder, ct);

            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, html, Utf8NoBom, ct);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _fileLock.Release();
        }

        _logger.LogDebug("Rendered issue {IssueId} with {TemplateId} to {Path}", issueId, template.Id, path);
        return path;
    }

    private async Task<string> RenderAsync(
        TemplateInfo template, IssueData issue, long issueId, IssueSettings layout, CancellationToken ct)
    {
        var source = await File.ReadAllTextAsync(template.EntryPath, ct);
        var parsed = Template.Parse(source, template.EntryPath);
        if (parsed.HasErrors)
        {
            var errors = string.Join(Environment.NewLine, parsed.Messages.Select(m => m.ToString()));
            throw new TemplateRenderException(template.Id, $"Template '{template.Id}' has errors:{Environment.NewLine}{errors}");
        }

        var labels = IssueLabels.For(issue.Language, _time.LocalTimeZone);
        if (!IssueTemplateModel.PaperSizes.TryGetValue(layout.PaperSize ?? "", out var paper))
        {
            _logger.LogWarning("Unknown paper size {PaperSize}; using A4", layout.PaperSize);
            paper = IssueTemplateModel.PaperSizes["A4"];
        }

        var model = IssueTemplateModel.Build(issue, issueId, layout, template.Format, labels, paper);
        var context = CreateContext(ct);
        context.PushGlobal(model);

        try
        {
            return await parsed.RenderAsync(context);
        }
        catch (ScriptRuntimeException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (ScriptRuntimeException e)
        {
            throw new TemplateRenderException(template.Id, $"Template '{template.Id}' failed: {e.Message}", e);
        }
    }

    /// <summary>
    /// A sandboxed context: no template loader (so no <c>include</c>), no access to members of .NET objects,
    /// bounded loops, recursion and output.
    /// </summary>
    private static TemplateContext CreateContext(CancellationToken ct) => new()
    {
        StrictVariables = true,
        TemplateLoader = null,
        MemberFilter = static _ => false,
        LoopLimit = LoopLimit,
        RecursiveLimit = RecursionLimit,
        OutputLimit = OutputLimit,
        RegexTimeOut = TimeSpan.FromSeconds(2),
        NewLine = "\n",
        CancellationToken = ct,
    };

    /// <summary>
    /// Copies everything in the template folder except the manifest and the entry file into the render folder.
    /// A file is copied only when it is missing there or differs in size or modification time.
    /// </summary>
    /// <returns>Number of files copied.</returns>
    internal int SyncAssets(TemplateInfo template, string targetFolder, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };

        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(template.Directory, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(template.Directory, file);
            if (string.Equals(relative, TemplateCatalog.ManifestFileName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(relative, template.EntryFile, StringComparison.OrdinalIgnoreCase))
                continue;

            var target = Path.Combine(targetFolder, relative);
            try
            {
                var src = new FileInfo(file);
                var dst = new FileInfo(target);
                if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc)
                    continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
                File.SetLastWriteTimeUtc(target, src.LastWriteTimeUtc);
                copied++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A stale asset (for example, a font held open by a viewer) is better than no issue at all.
                _logger.LogWarning(e, "Cannot copy template asset {Asset} of {TemplateId}", relative, template.Id);
            }
        }

        if (copied > 0)
            _logger.LogDebug("Copied {Count} assets of template {TemplateId} to {Folder}", copied, template.Id, targetFolder);
        return copied;
    }
}
