using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Issues;

namespace PaperAi.Core.Tests.Issues;

public class TemplateCatalogTests
{
    [Fact]
    public void Finds_bundled_templates()
    {
        using var temp = new TempDirectory();
        var catalog = new TemplateCatalog(IssueTestKit.Paths(temp), NullLogger<TemplateCatalog>.Instance);

        var templates = catalog.List();

        Assert.Equal(["digest", "markdown", "newspaper"], templates.Select(t => t.Id));
        Assert.All(templates, t => Assert.False(t.IsUserTemplate));
        Assert.All(templates, t => Assert.True(File.Exists(t.EntryPath)));

        var newspaper = catalog.Get("newspaper");
        Assert.Equal(TemplateFormat.Html, newspaper.Format);
        Assert.Equal("template.html", newspaper.EntryFile);
        Assert.Equal("Газета", newspaper.Name.Get(new CultureInfo("ru-RU")));
        Assert.Equal("Newspaper", newspaper.Name.Get(new CultureInfo("de-DE")));

        Assert.Equal(TemplateFormat.Html, catalog.Get("digest").Format);
        Assert.Equal(TemplateFormat.Markdown, catalog.Get("markdown").Format);
        Assert.Equal("template.md", catalog.Get("markdown").EntryFile);
    }

    [Fact]
    public void Lookup_ignores_case()
    {
        using var temp = new TempDirectory();
        var catalog = new TemplateCatalog(IssueTestKit.Paths(temp), NullLogger<TemplateCatalog>.Instance);

        Assert.Equal("newspaper", catalog.Get("NewsPaper").Id);
    }

    [Fact]
    public void User_template_with_the_same_name_overrides_the_bundled_one()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        var folder = IssueTestKit.WriteUserTemplate(paths, "newspaper", IssueTestKit.HtmlManifest, ("template.html", "<p>mine</p>"));
        IssueTestKit.WriteUserTemplate(paths, "extra", """{ "name": "Extra", "format": "markdown", "entry": "x.md" }""", ("x.md", "# x"));

        var catalog = new TemplateCatalog(paths, NullLogger<TemplateCatalog>.Instance);

        var newspaper = catalog.Get("newspaper");
        Assert.True(newspaper.IsUserTemplate);
        Assert.Equal(Path.GetFullPath(folder), newspaper.Directory);
        Assert.Equal("Мини", newspaper.Name.Get(new CultureInfo("ru")));

        var extra = catalog.Get("extra");
        Assert.Equal("Extra", extra.Name.Get(CultureInfo.InvariantCulture));
        Assert.Equal(4, catalog.List().Count);
    }

    [Fact]
    public void Broken_user_templates_are_skipped_and_logged()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        IssueTestKit.WriteUserTemplate(paths, "bad-json", "{ not json", ("template.html", "x"));
        IssueTestKit.WriteUserTemplate(paths, "no-entry", IssueTestKit.HtmlManifest);
        IssueTestKit.WriteUserTemplate(paths, "bad-format", """{ "format": "pdf", "entry": "template.html" }""", ("template.html", "x"));
        IssueTestKit.WriteUserTemplate(paths, "escape", """{ "format": "html", "entry": "../escape.html" }""", ("template.html", "x"));
        // A broken override must not hide the bundled template.
        IssueTestKit.WriteUserTemplate(paths, "digest", "[]", ("template.html", "x"));
        Directory.CreateDirectory(Path.Combine(paths.UserTemplatesDirectory, "not-a-template"));
        var logger = new ListLogger<TemplateCatalog>();

        var templates = new TemplateCatalog(paths, logger).List();

        Assert.Equal(["digest", "markdown", "newspaper"], templates.Select(t => t.Id));
        Assert.False(templates.Single(t => t.Id == "digest").IsUserTemplate);
        var warnings = logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, m => m.Contains("bad-json"));
        Assert.Contains(warnings, m => m.Contains("no-entry") && m.Contains("missing"));
        Assert.Contains(warnings, m => m.Contains("bad-format") && m.Contains("pdf"));
        Assert.Contains(warnings, m => m.Contains("escape"));
    }

    [Fact]
    public void Unknown_template_gives_a_clear_exception()
    {
        using var temp = new TempDirectory();
        var catalog = new TemplateCatalog(IssueTestKit.Paths(temp), NullLogger<TemplateCatalog>.Instance);

        var e = Assert.Throws<TemplateNotFoundException>(() => catalog.Get("tabloid"));

        Assert.Equal("tabloid", e.TemplateId);
        Assert.Contains("'tabloid'", e.Message);
        Assert.Null(catalog.Find("tabloid"));
    }

    [Fact]
    public void Missing_folders_mean_no_templates()
    {
        using var temp = new TempDirectory();
        var catalog = new TemplateCatalog(IssueTestKit.Paths(temp, appDirectory: temp.Combine("nowhere")), NullLogger<TemplateCatalog>.Instance);

        Assert.Empty(catalog.List());
    }
}
