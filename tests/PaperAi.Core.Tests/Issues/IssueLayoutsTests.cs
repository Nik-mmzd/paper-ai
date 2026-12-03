using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Issues;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests.Issues;

public class IssueLayoutsTests
{
    [Fact]
    public async Task Plugin_layouts_are_listed_after_template_folders_and_rendered_into_their_own_folder()
    {
        using var kit = new Kit(new CardsPlugin());
        var ct = TestContext.Current.CancellationToken;

        var layouts = await kit.Layouts.ListAsync(ct);
        Assert.Contains(layouts, l => l is { Id: "newspaper", PluginId: null });
        Assert.Equal("cards:cards", layouts[^1].Id);

        var page = await kit.Renderer.RenderHtmlFileAsync(kit.Issue, 7, "cards:cards", new IssueSettings { PaperSize = "A5" }, ct);

        Assert.EndsWith(Path.Combine("cards", "cards", "issue-7", "index.html"), page);
        var html = await File.ReadAllTextAsync(page, ct);
        Assert.Contains("A5", html);
        Assert.Contains(kit.Issue.Lead!.Title, html);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(page)!, "cards.css")));
    }

    [Theory]
    [InlineData("fail")]
    [InlineData("escape")]
    public async Task A_failing_or_misbehaving_plugin_is_a_template_error(string mode)
    {
        using var kit = new Kit(new CardsPlugin(mode));

        await Assert.ThrowsAsync<TemplateRenderException>(() =>
            kit.Renderer.RenderHtmlFileAsync(kit.Issue, 1, "cards:cards", new IssueSettings(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_layout_of_a_removed_plugin_is_not_found()
    {
        using var kit = new Kit();

        await Assert.ThrowsAsync<TemplateNotFoundException>(() =>
            kit.Renderer.RenderHtmlFileAsync(kit.Issue, 1, "cards:cards", new IssueSettings(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_document_carries_the_notes_in_plain_text()
    {
        var issue = IssueTestKit.LoadSample("ru");

        var doc = IssueLayouts.ToDocument(issue, 12);

        Assert.Equal(12, doc.Number);
        Assert.Equal(issue.Lead!.Title, doc.Lead!.Title);
        Assert.Equal(issue.Sections.Select(s => s.Notes.Count), doc.Rubrics.Select(r => r.Articles.Count));
        Assert.Equal(issue.Sections[0].Notes[0].Sources[0].SourceName, doc.Rubrics[0].Articles[0].Sources[0].Name);
    }

    [Fact]
    public async Task A_plugin_file_format_is_saved_under_the_configured_name_and_extension()
    {
        using var kit = new Kit(new WordPlugin());
        var ct = TestContext.Current.CancellationToken;
        var folder = kit.Combine("exports");

        var formats = await kit.Layouts.ListFileFormatsAsync(ct);
        var first = await kit.Layouts.ExportAsync(kit.Issue, 3, "word:docx", folder, "Issue 3", new IssueSettings(), ct);
        var second = await kit.Layouts.ExportAsync(kit.Issue, 3, "word:docx", folder, "Issue 3", new IssueSettings(), ct);

        var format = Assert.Single(formats);
        Assert.Equal(("word:docx", ".docx", "word"), (format.Id, format.Extension, format.PluginId));
        Assert.Equal(Path.Combine(folder, "Issue 3.docx"), first);
        Assert.NotEqual(first, second);
        Assert.Contains(kit.Issue.Lead!.Title, await File.ReadAllTextAsync(first, ct));
        Assert.Empty(Directory.GetDirectories(kit.Combine("data", "render", "exports")));
    }

    [Theory]
    [InlineData("escape")]
    [InlineData("fail")]
    public async Task A_misbehaving_format_plugin_writes_nothing(string mode)
    {
        using var kit = new Kit(new WordPlugin(mode));
        var folder = kit.Combine("exports");

        await Assert.ThrowsAsync<TemplateRenderException>(() =>
            kit.Layouts.ExportAsync(kit.Issue, 3, "word:docx", folder, "Issue 3", new IssueSettings(), TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any());
    }

    [Fact]
    public async Task After_a_run_every_enabled_format_is_written_even_if_one_fails()
    {
        using var kit = new Kit(new WordPlugin());
        var settings = new AppSettings();
        settings.Output.Formats =
        [
            new FormatOutputSettings { Id = "missing:pub", Enabled = true, Folder = kit.Combine("pub") },
            new FormatOutputSettings { Id = "word:docx", Enabled = true, Folder = kit.Combine("docx") },
            new FormatOutputSettings { Id = "word:off", Enabled = false },
        ];
        var output = new PaperAi.Core.Output.PluginFormatsOutput(kit.Layouts, kit.Paths, TimeProvider.System);

        Assert.True(output.IsEnabled(settings, PaperAi.Core.Storage.RunTrigger.Scheduled));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            output.WriteAsync(5, kit.Issue, settings, TestContext.Current.CancellationToken));

        Assert.Contains("missing:pub", error.Message);
        Assert.Single(Directory.GetFiles(kit.Combine("docx"), "*.docx"));
    }

    [Theory]
    [InlineData(".DOCX", null, ".docx")]
    [InlineData(".cards.txt", null, ".cards.txt")]
    [InlineData("docx", ".txt", ".txt")]
    [InlineData(".a/b", null, ".bin")]
    [InlineData("..", null, ".bin")]
    public void Extensions_are_checked(string extension, string? fallback, string expected) =>
        Assert.Equal(expected, IssueLayouts.CleanExtension(extension, fallback));

    private sealed class WordPlugin(string mode = "ok") : IPresentationPlugin
    {
        public PluginInfo Info { get; } = new("word", "Word export", "1.0");
        public SettingsSchema PluginSettings => SettingsSchema.Empty;
        public IReadOnlyList<IssueFileFormat> FileFormats { get; } = [new("docx", LocalizedText.EnRu("Word", "Word"), ".DOCX")];

        public Task InitializeAsync(IPluginHost host, CancellationToken ct) => Task.CompletedTask;

        public async Task<string> ExportAsync(IssueDocument issue, ExportRequest request, CancellationToken ct)
        {
            if (mode == "fail")
                throw new InvalidOperationException("Word is busy");
            if (mode == "escape")
                return "../../elsewhere.docx";
            await File.WriteAllTextAsync(Path.Combine(request.OutputDirectory, "out.tmp"), "Word: " + issue.Lead?.Title, ct);
            return "out.tmp";
        }
    }

    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public Kit(params IPlugin[] plugins)
        {
            var paths = Paths = IssueTestKit.Paths(_temp);
            var templates = new TemplateCatalog(paths, NullLogger<TemplateCatalog>.Instance);
            var catalog = new SourceCatalog(plugins, paths, new Secrets.MemorySecretStore(),
                new JsonSettingsStore(paths.SettingsFile, NullLogger<JsonSettingsStore>.Instance), new HttpClient(), TimeProvider.System,
                NullLoggerFactory.Instance);
            Layouts = new IssueLayouts(templates, catalog, paths, NullLogger<IssueLayouts>.Instance);
            Renderer = new IssueRenderer(paths, templates, TimeProvider.System, NullLogger<IssueRenderer>.Instance, Layouts);
        }

        public PaperAi.Core.Paths.PortableAppPaths Paths { get; }
        public IssueLayouts Layouts { get; }
        public string Combine(params string[] parts) => _temp.Combine(parts);
        public IssueRenderer Renderer { get; }
        public IssueData Issue { get; } = IssueTestKit.LoadSample("ru");

        public void Dispose() => _temp.Dispose();
    }

    private sealed class CardsPlugin(string mode = "ok") : IPresentationPlugin
    {
        public PluginInfo Info { get; } = new("cards", "Cards", "1.0");
        public SettingsSchema PluginSettings => SettingsSchema.Empty;
        public IReadOnlyList<IssueLayout> Layouts { get; } = [new("cards", LocalizedText.EnRu("Cards", "Карточки"))];

        public Task InitializeAsync(IPluginHost host, CancellationToken ct) => Task.CompletedTask;

        public async Task<string> RenderAsync(IssueDocument issue, RenderRequest request, CancellationToken ct)
        {
            if (mode == "fail")
                throw new InvalidOperationException("no cards today");
            if (mode == "escape")
                return "..\\..\\outside.html";
            await File.WriteAllTextAsync(Path.Combine(request.OutputDirectory, "cards.css"), "body { }", ct);
            await File.WriteAllTextAsync(Path.Combine(request.OutputDirectory, "index.html"),
                $"<html><body data-paper='{request.PaperSize}'><h1>{issue.Lead?.Title}</h1></body></html>", ct);
            return "index.html";
        }
    }
}
