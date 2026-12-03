namespace PaperAi.Sources.Rss.Tests;

public class HtmlContentTests
{
    private static readonly Uri Base = new("https://news.example.com/articles/1001");

    [Fact]
    public void Keeps_paragraphs_line_breaks_list_items_and_headings()
    {
        const string html = """
            <h2>Title</h2>
            <p>First   paragraph
            spans lines.</p><p>Second<br>line</p>
            <ul><li>One</li><li>Two</li></ul>
            <div>Block</div><span>inline</span> <b>bold</b>
            """;

        var content = HtmlContent.From(html, Base);

        Assert.Equal("Title\n\nFirst paragraph spans lines.\n\nSecond\nline\n\nOne\nTwo\n\nBlock\ninline bold", content.Text);
    }

    [Fact]
    public void Collapses_runs_of_breaks_into_one_blank_line()
    {
        var content = HtmlContent.From("<p>A</p><br><br><br><p></p><p>B<br><br><br><br>C</p>", Base);

        Assert.Equal("A\n\nB\n\nC", content.Text);
    }

    [Fact]
    public void Decodes_entities_and_drops_images_scripts_and_styles()
    {
        const string html = "<p>Fish &amp; chips&nbsp;&mdash; caf&eacute; &#8217;quoted&#x2019; &lt;tag&gt;</p>"
                            + "<img src=\"a.jpg\" alt=\"ALT\"><script>var x = 1;</script><style>p{}</style><noscript>NS</noscript>";

        var content = HtmlContent.From(html, Base);

        Assert.Equal("Fish & chips — café ’quoted’ <tag>", content.Text);
    }

    [Fact]
    public void Plain_text_keeps_its_line_breaks()
    {
        var content = HtmlContent.From("Line one\r\nline two\n\n\n\n  Paragraph &amp; more  ", Base);

        Assert.Equal("Line one\nline two\n\nParagraph & more", content.Text);
        Assert.Empty(content.Links);
    }

    [Fact]
    public void Preformatted_text_keeps_lines()
    {
        var content = HtmlContent.From("<p>Run:</p><pre>make\nmake install</pre>", Base);

        Assert.Equal("Run:\n\nmake\nmake install", content.Text);
    }

    [Fact]
    public void Links_are_absolute_http_only_deduplicated_and_in_order()
    {
        const string html = """
            <p><a href="/related/1">rel</a> <a href="https://other.example.org/x">abs</a>
            <a href="../up">up</a> <a href="//cdn.example.net/file">proto</a>
            <a href="/related/1">dup</a> <a href="mailto:a@example.com">mail</a>
            <a href="javascript:void(0)">js</a> <a href="#top">anchor</a> <a>no href</a></p>
            <img src="https://images.example.com/pic.jpg">
            """;

        var content = HtmlContent.From(html, Base);

        Assert.Equal(
            [
                "https://news.example.com/related/1",
                "https://other.example.org/x",
                "https://news.example.com/up",
                "https://cdn.example.net/file",
            ],
            content.Links);
    }

    [Fact]
    public void Relative_links_without_base_are_dropped()
    {
        var content = HtmlContent.From("<a href=\"/relative\">x</a><a href=\"https://ok.example/\">y</a>", null);

        Assert.Equal(["https://ok.example/"], content.Links);
    }

    [Fact]
    public void Text_without_quotes_skips_blockquotes()
    {
        var content = HtmlContent.From("<blockquote><p>Quoted post</p></blockquote><p>The reply</p>", Base);

        Assert.Equal("Quoted post\n\nThe reply", content.Text);
        Assert.Equal("The reply", content.TextWithoutQuotes);
    }

    [Fact]
    public void Empty_markup_gives_empty_content()
    {
        Assert.Same(HtmlContent.Empty, HtmlContent.From(null, Base));
        Assert.Same(HtmlContent.Empty, HtmlContent.From("   ", Base));
    }
}
