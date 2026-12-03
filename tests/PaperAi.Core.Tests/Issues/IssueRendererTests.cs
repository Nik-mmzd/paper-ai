using PaperAi.Core.Issues;

namespace PaperAi.Core.Tests.Issues;

public class IssueRendererTests
{
    private const string Nbsp = " ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Newspaper_renders_the_russian_sample()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var html = await renderer.RenderTextAsync(issue, 42, "newspaper", IssueTestKit.Layout(), Ct);

        Assert.StartsWith("<!doctype html>", html);
        Assert.Contains("<html lang=\"ru\">", html);
        Assert.Contains("<h1 class=\"publication\">Утренний листок</h1>", html);
        Assert.Contains("Четверг, 3 декабря 2026", html);
        Assert.Contains($"Выпуск №{Nbsp}42", html);
        Assert.Contains("2 декабря, 09:00 — 3 декабря 2026, 09:00", html);
        Assert.Contains("<h2 class=\"lead-title\">Правительство утвердило программу модернизации электросетей до 2030 года</h2>", html);
        foreach (var rubric in new[] { "Экономика", "Технологии", "Наука", "Общество", "Культура", "Спорт" })
            Assert.Contains($"<h2 class=\"rubric-title\">{rubric}</h2>", html);
        Assert.Equal(15, Count(html, "<article class=\"note importance-"));
        Assert.Contains("size: A4;", html);
        Assert.Contains("--columns: 3;", html);
        Assert.Contains("--font-scale: 1;", html);

        // Paragraphs and the source line under each note: name, link host and time.
        Assert.Contains("<p>Следующее заседание по ставке запланировано на февраль.", html);
        Assert.Contains("Деловой вестник (<a href=\"https://www.delovoy-vestnik.example/finance/2026/12/02/stavka\">delovoy-vestnik.example</a>, ", html);
        Assert.Contains($">2{Nbsp}дек., 13:31</time>", html);
        Assert.Contains("ИТ-заметки (<time", html);

        // Only non-zero counters make it into the stats line.
        Assert.Contains("Собрано: 214 · отсеяно правилами: 11 · реклама: 8 · неинтересно: 63 · повторы: 29 · сверх лимитов: 14 · недоступных источников: 1", html);
        Assert.DoesNotContain("не обработано", html);

        // The lead comes before the first rubric.
        Assert.True(html.IndexOf("lead-title", StringComparison.Ordinal) < html.IndexOf("rubric-title", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Digest_renders_sources_as_links()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var html = await renderer.RenderTextAsync(issue, 42, "digest", IssueTestKit.Layout(), Ct);

        Assert.Contains("<html lang=\"ru\">", html);
        Assert.Contains("<a href=\"https://lentadnya.example/economy/77120\">Лента дня</a>", html);
        Assert.Contains("Источники: <span class=\"source\">", html);
        Assert.Contains("Источник: <span class=\"source\">", html);
        Assert.Contains("<a href=\"#rubric-1\">Экономика</a>", html);
        Assert.Contains("id=\"rubric-6\"", html);
        Assert.Contains("О выпуске.", html);
    }

    [Fact]
    public async Task Markdown_renders_headings_links_and_stats()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var md = await renderer.RenderTextAsync(issue, 42, "markdown", IssueTestKit.Layout(), Ct);

        Assert.StartsWith("# Утренний листок — 3 декабря 2026\n\n", md);
        Assert.Contains($"Выпуск №{Nbsp}42 · За период: 2 декабря, 09:00 — 3 декабря 2026, 09:00\n", md);
        Assert.Contains("\n## Главное\n\n### Правительство утвердило программу модернизации электросетей до 2030 года\n\n", md);
        Assert.Contains("\n## Экономика\n\n### Банк России сохранил ключевую ставку на уровне 14%\n\n", md);
        Assert.Contains("\n\nСледующее заседание по ставке запланировано на февраль.", md);
        Assert.Contains(
            $"*Источники: [Деловой вестник](https://www.delovoy-vestnik.example/news/2026/12/02/elektroseti-2030), 2{Nbsp}дек., 18:40; " +
            $"[Лента дня](https://lentadnya.example/economy/77120), 2{Nbsp}дек., 19:05; [Экономика без шума](https://t.me/econ_bez_shuma/4812), 07:12*\n",
            md);
        Assert.Contains($"*Источники: [Технодайджест](https://technodigest.example/cloud/outage-dec-2), 2{Nbsp}дек., 22:30; ИТ-заметки, 2{Nbsp}дек., 21:15;", md);
        Assert.True(md.IndexOf("## Главное", StringComparison.Ordinal) < md.IndexOf("## Экономика", StringComparison.Ordinal));
        Assert.Contains("\n---\n\nСобрано: 214 · ", md);
        Assert.EndsWith("Подготовлено в Paper AI\n", md);
        Assert.DoesNotContain("\n\n\n", md);
        Assert.DoesNotContain("\r", md);
    }

    [Fact]
    public async Task Data_is_escaped_for_html_and_markdown()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        foreach (var template in new[] { "newspaper", "digest" })
        {
            var html = await renderer.RenderTextAsync(issue, 42, template, IssueTestKit.Layout(), Ct);

            Assert.Contains("Разработчики спорят о теге &lt;b&gt; &amp; &quot;кавычках&quot; в заголовках", html);
            Assert.Contains("строка вида &lt;script&gt;alert(1)&lt;/script&gt; в отдельных", html);
            Assert.DoesNotContain("<b>", html);
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("javascript:", html);
        }

        var md = await renderer.RenderTextAsync(issue, 42, "markdown", IssueTestKit.Layout(), Ct);
        Assert.Contains("### Разработчики спорят о теге \\<b\\> & \"кавычках\" в заголовках", md);
        Assert.Contains("*Источник: Технодайджест, ", md);
        Assert.DoesNotContain("javascript:", md);
    }

    [Fact]
    public async Task Hostile_text_cannot_break_out_of_markup()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var note = new IssueNote(
            "R'\"<x>", "T\"><img src=x onerror=alert(1)>", "1. not a list\n\n# not a heading\n\n[link](javascript:x) *bold*", 3,
            [new IssueSource("S\"><a", "https://example.com/a\"b?c=<d>&e=(f)", null, DateTimeOffset.UnixEpoch)]);
        var issue = IssueTestKit.LoadSample("en") with
        {
            Language = "en\"><script>",
            Lead = null,
            Sections = [new IssueSection("R'\"<x>", [note])],
        };

        var html = await renderer.RenderTextAsync(issue, 1, "digest", IssueTestKit.Layout(), Ct);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("T&quot;&gt;&lt;img src=x onerror=alert(1)&gt;", html);
        Assert.Contains("href=\"https://example.com/a%22b?c=%3Cd%3E&amp;e=(f)\"", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<script", html);

        var md = await renderer.RenderTextAsync(issue, 1, "markdown", IssueTestKit.Layout(), Ct);
        Assert.Contains("\n1\\. not a list\n", md);
        Assert.Contains("\n\\# not a heading\n", md);
        Assert.Contains("\n\\[link\\](javascript:x) \\*bold\\*\n", md);
        Assert.Contains("[S\"\\>\\<a](https://example.com/a%22b?c=%3Cd%3E&e=%28f%29)", md);
    }

    [Fact]
    public async Task English_sample_gets_english_labels_and_lang()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("en");

        var html = await renderer.RenderTextAsync(issue, 7, "newspaper", IssueTestKit.Layout(), Ct);

        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("Thursday, December 3, 2026", html);
        Assert.Contains($"Issue No.{Nbsp}7", html);
        Assert.Contains($"Covering: <time datetime=\"2026-12-03T03:00:00+03:00/2026-12-03T09:00:00+03:00\">December 3, 2026, 3:00{Nbsp}AM–9:00{Nbsp}AM</time>", html);
        Assert.Contains("Top story", html);
        Assert.Contains("Collected: 37 · filtered by rules: 2 · not interesting: 9 · repeats: 5", html);
        Assert.DoesNotContain("ads:", html);
    }

    [Fact]
    public async Task Layout_settings_reach_the_template()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var a5 = await renderer.RenderTextAsync(issue, 1, "newspaper", IssueTestKit.Layout("A5", 115, "Вечерний листок"), Ct);
        Assert.Contains("size: A5;", a5);
        Assert.Contains("--columns: 2;", a5);
        Assert.Contains("--font-scale: 1.15;", a5);
        Assert.Contains("<body class=\"paper-a5\">", a5);
        // The issue keeps the name it was published under; the setting applies to new issues.
        Assert.Contains("<h1 class=\"publication\">Утренний листок</h1>", a5);

        var letter = await renderer.RenderTextAsync(issue, 1, "digest", IssueTestKit.Layout("letter", 90), Ct);
        Assert.Contains("size: letter;", letter);
        Assert.Contains("--font-scale: 0.9;", letter);

        var unknown = await renderer.RenderTextAsync(issue, 1, "newspaper", IssueTestKit.Layout("B5"), Ct);
        Assert.Contains("size: A4;", unknown);
    }

    [Fact]
    public async Task Empty_issue_says_so()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru") with { Lead = null, Sections = [], Stats = new IssueStats() };

        foreach (var template in new[] { "newspaper", "digest", "markdown" })
        {
            var text = await renderer.RenderTextAsync(issue, 1, template, IssueTestKit.Layout(), Ct);

            Assert.Contains("За этот период новостей нет.", text);
            Assert.DoesNotContain("Собрано:", text);
        }
    }

    [Fact]
    public async Task Notes_without_sources_have_no_source_line()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru") with
        {
            Lead = null,
            Sections = [new IssueSection("Разное", [new IssueNote("Разное", "Заголовок", "Текст.", 2, [])])],
        };

        foreach (var template in new[] { "newspaper", "digest" })
        {
            var html = await renderer.RenderTextAsync(issue, 1, template, IssueTestKit.Layout(), Ct);
            Assert.Contains("<p>Текст.</p>", html);
            Assert.DoesNotContain("class=\"sources\"", html);
        }

        var md = await renderer.RenderTextAsync(issue, 1, "markdown", IssueTestKit.Layout(), Ct);
        Assert.Contains("### Заголовок\n\nТекст.\n\n---\n", md);
    }

    [Fact]
    public async Task Html_file_is_written_with_template_assets_next_to_it()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        var renderer = IssueTestKit.Renderer(paths);
        var issue = IssueTestKit.LoadSample("ru");

        var path = await renderer.RenderHtmlFileAsync(issue, 42, "newspaper", IssueTestKit.Layout(), Ct);

        var folder = Path.Combine(paths.RenderDirectory, "newspaper");
        Assert.Equal(Path.Combine(folder, "issue-42.html"), path);
        Assert.Contains("<html lang=\"ru\">", await File.ReadAllTextAsync(path, Ct));
        Assert.True(File.Exists(Path.Combine(folder, "style.css")));
        Assert.True(File.Exists(Path.Combine(folder, "fonts", "ptserif", "PT_Serif-Web-Regular.ttf")));
        Assert.True(File.Exists(Path.Combine(folder, "fonts", "ptserif", "OFL.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "template.html")));
        Assert.False(File.Exists(Path.Combine(folder, "template.json")));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));

        // Fonts referenced by the stylesheet exist relative to the HTML file.
        var css = await File.ReadAllTextAsync(Path.Combine(folder, "style.css"), Ct);
        foreach (var url in System.Text.RegularExpressions.Regex.Matches(css, "url\\(\"([^\"]+)\"\\)").Select(m => m.Groups[1].Value))
            Assert.True(File.Exists(Path.Combine(folder, url)), url);
    }

    [Fact]
    public async Task Unchanged_assets_are_not_copied_again()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        var source = IssueTestKit.WriteUserTemplate(
            paths, "mini", IssueTestKit.HtmlManifest,
            ("template.html", "<html lang=\"{{ issue.language }}\"><p>{{ issue.publication }}</p></html>"),
            ("style.css", "p { color: red }"),
            (Path.Combine("sub", "asset.txt"), "original"));
        var renderer = IssueTestKit.Renderer(paths);
        var issue = IssueTestKit.LoadSample("en");
        var target = Path.Combine(paths.RenderDirectory, "mini", "sub", "asset.txt");

        await renderer.RenderHtmlFileAsync(issue, 1, "mini", IssueTestKit.Layout(), Ct);
        Assert.Equal("original", await File.ReadAllTextAsync(target, Ct));

        // Same size and timestamp: the file counts as unchanged and is left alone.
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(source, "sub", "asset.txt"));
        await File.WriteAllTextAsync(target, "ORIGINAL", Ct);
        File.SetLastWriteTimeUtc(target, stamp);
        await renderer.RenderHtmlFileAsync(issue, 2, "mini", IssueTestKit.Layout(), Ct);
        Assert.Equal("ORIGINAL", await File.ReadAllTextAsync(target, Ct));
        Assert.True(File.Exists(Path.Combine(paths.RenderDirectory, "mini", "issue-2.html")));

        // A changed source is copied again.
        File.SetLastWriteTimeUtc(Path.Combine(source, "sub", "asset.txt"), stamp.AddMinutes(1));
        await renderer.RenderHtmlFileAsync(issue, 3, "mini", IssueTestKit.Layout(), Ct);
        Assert.Equal("original", await File.ReadAllTextAsync(target, Ct));
    }

    [Fact]
    public void Sync_reports_how_many_files_it_copied()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        var renderer = IssueTestKit.Renderer(paths);
        var template = new TemplateCatalog(paths, Microsoft.Extensions.Logging.Abstractions.NullLogger<TemplateCatalog>.Instance).Get("newspaper");
        var target = temp.Combine("render-target");

        var first = renderer.SyncAssets(template, target, Ct);
        var second = renderer.SyncAssets(template, target, Ct);

        Assert.Equal(9, first); // style.css, six fonts, two licenses
        Assert.Equal(0, second);
    }

    [Fact]
    public async Task Unknown_template_id_gives_a_clear_exception()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        var issue = IssueTestKit.LoadSample("ru");

        var e = await Assert.ThrowsAsync<TemplateNotFoundException>(
            () => renderer.RenderTextAsync(issue, 1, "tabloid", IssueTestKit.Layout(), Ct));
        Assert.Contains("'tabloid'", e.Message);

        await Assert.ThrowsAsync<TemplateNotFoundException>(
            () => renderer.RenderHtmlFileAsync(issue, 1, "tabloid", IssueTestKit.Layout(), Ct));
    }

    [Fact]
    public async Task Markdown_template_cannot_be_rendered_to_an_html_file()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => renderer.RenderHtmlFileAsync(IssueTestKit.LoadSample("ru"), 1, "markdown", IssueTestKit.Layout(), Ct));
    }

    [Theory]
    [InlineData("{{ if }}", "has errors")]
    [InlineData("{{ include 'secret.txt' }}", "failed")]
    [InlineData("{{ for i in 1..1000000 }}{{ end }}", "LoopLimit")]
    [InlineData("{{ while true }}{{ end }}", "iteration limit")]
    [InlineData("{{ func f(x); ret f(x); end; f(1) }}", "recursive")]
    [InlineData("{{ unknown_variable }}", "failed")]
    public async Task Bad_or_hostile_templates_fail_with_a_render_exception(string body, string expected)
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        IssueTestKit.WriteUserTemplate(paths, "evil", IssueTestKit.HtmlManifest, ("template.html", body), ("secret.txt", "secret"));
        var renderer = IssueTestKit.Renderer(paths);

        var e = await Assert.ThrowsAsync<TemplateRenderException>(
            () => renderer.RenderTextAsync(IssueTestKit.LoadSample("ru"), 1, "evil", IssueTestKit.Layout(), Ct));

        Assert.Equal("evil", e.TemplateId);
        Assert.Contains(expected, e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Templates_see_only_the_model_not_dotnet_objects()
    {
        using var temp = new TempDirectory();
        var paths = IssueTestKit.Paths(temp);
        IssueTestKit.WriteUserTemplate(
            paths, "probe", IssueTestKit.HtmlManifest,
            ("template.html", "[{{ date.now.year }}][{{ issue.number }}][{{ (issue.stats.line | string.size) > 0 }}][{{ (split_paragraphs \"a\\n\\nb\").size }}]"));
        var renderer = IssueTestKit.Renderer(paths);

        var text = await renderer.RenderTextAsync(IssueTestKit.LoadSample("ru"), 5, "probe", IssueTestKit.Layout(), Ct);

        Assert.Equal("[][5][true][2]", text);
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var temp = new TempDirectory();
        var renderer = IssueTestKit.Renderer(IssueTestKit.Paths(temp));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => renderer.RenderTextAsync(IssueTestKit.LoadSample("ru"), 1, "newspaper", IssueTestKit.Layout(), cts.Token));
    }

    [Fact]
    public void Paragraphs_split_at_blank_lines()
    {
        Assert.Equal(["a", "b c"], IssueTemplateModel.SplitParagraphs("  a \r\n\r\n\r\nb\nc\n\n"));
        Assert.Empty(IssueTemplateModel.SplitParagraphs("  \n "));
        Assert.Empty(IssueTemplateModel.SplitParagraphs(null));
    }

    private static int Count(string text, string fragment)
    {
        var count = 0;
        for (var i = text.IndexOf(fragment, StringComparison.Ordinal); i >= 0; i = text.IndexOf(fragment, i + 1, StringComparison.Ordinal))
            count++;
        return count;
    }
}
