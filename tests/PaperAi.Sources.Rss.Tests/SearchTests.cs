using System.Net;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss.Tests;

public class SearchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<SourceCandidate>> SearchAsync(FakeHttpHandler handler, string query)
    {
        using var host = new FakePluginHost(handler);
        var plugin = new RssSourcePlugin();
        await plugin.InitializeAsync(host, Ct);

        var found = new List<SourceCandidate>();
        await foreach (var candidate in plugin.SearchSourcesAsync(query, Ct))
            found.Add(candidate);
        return found;
    }

    [Theory]
    [InlineData("https://t.example/feed.xml", "https://t.example/feed.xml")]
    [InlineData("  t.example/feed.xml ", "https://t.example/feed.xml")]
    public async Task Feed_address_yields_the_feed(string query, string expectedUrl)
    {
        var handler = new FakeHttpHandler(_ => Samples.Ok(Samples.Bytes("telegram-feed.xml")));

        var found = await SearchAsync(handler, query);

        var candidate = Assert.Single(found);
        Assert.Equal("Городские новости - Telegram Channel", candidate.Title);
        Assert.Equal(expectedUrl, candidate.Settings.Get(RssSourcePlugin.UrlKey));
        Assert.Equal(expectedUrl, candidate.Description);
        Assert.Equal(new Uri(expectedUrl), Assert.Single(handler.Requests).Url);
    }

    [Fact]
    public async Task Web_page_yields_its_alternate_feeds()
    {
        var handler = new FakeHttpHandler(_ => Samples.Ok(Samples.Bytes("page-with-alternates.html"), "text/html; charset=utf-8"));

        var found = await SearchAsync(handler, "site.example/section/index.html");

        Assert.Equal(
            [
                ("Все новости", "https://site.example/rss/all.xml"),
                ("Example Site — главная", "https://site.example/atom"),
                ("JSON", "https://site.example/section/feed.json"),
            ],
            found.Select(c => (c.Title, c.Settings.Get(RssSourcePlugin.UrlKey))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("linux news")]
    [InlineData("opennet")]
    [InlineData("ftp://files.example/feed.xml")]
    [InlineData("editor@news.example")]
    public async Task Query_that_is_not_an_address_yields_nothing_without_network(string query)
    {
        var handler = new FakeHttpHandler(_ => throw new InvalidOperationException("No request expected."));

        var found = await SearchAsync(handler, query);

        Assert.Empty(found);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Errors_yield_nothing()
    {
        var handler = new FakeHttpHandler(_ => Samples.Status(HttpStatusCode.NotFound));

        Assert.Empty(await SearchAsync(handler, "https://missing.example/feed"));
    }

    [Fact]
    public async Task Content_that_is_neither_feed_nor_page_yields_nothing()
    {
        var handler = new FakeHttpHandler(_ => Samples.Ok("just some text"u8.ToArray(), "text/plain"));

        Assert.Empty(await SearchAsync(handler, "https://plain.example/"));
    }
}
