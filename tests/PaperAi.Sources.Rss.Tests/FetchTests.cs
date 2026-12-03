using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss.Tests;

public class FetchTests
{
    private const string FeedUrl = "https://news.example.com/feed.xml";

    private static readonly DateTimeOffset LongAgo = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SourceConfig Source(string url = FeedUrl, string? fullText = null) =>
        new(1, "Test source", new SettingsValues(
        [
            new KeyValuePair<string, string?>(RssSourcePlugin.UrlKey, url),
            new KeyValuePair<string, string?>(RssSourcePlugin.FullTextKey, fullText),
        ]));

    private static FetchRequest Request(string? cursor = null, DateTimeOffset? notBefore = null, int maxItems = 100) =>
        new(cursor, notBefore ?? LongAgo, maxItems, 0);

    private static async Task<(RssSourcePlugin Plugin, FakePluginHost Host)> CreateAsync(FakeHttpHandler handler, FakeTimeProvider? time = null)
    {
        var host = new FakePluginHost(handler, time);
        var plugin = new RssSourcePlugin();
        await plugin.InitializeAsync(host, Ct);
        return (plugin, host);
    }

    private static FakeHttpHandler Serving(byte[] body, string? contentType = "application/rss+xml", params (string, string)[] headers) =>
        new(_ => Samples.Ok(body, contentType, headers));

    [Fact]
    public async Task Maps_rss20_items_with_content_encoded()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("rss20-content.xml")));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        var first = Assert.Single(result.Items, i => i.ExternalId == "news-1001");
        Assert.Equal("Tom & Jerry’s comeback", first.Title);
        Assert.Equal("https://news.example.com/articles/1001", first.Url);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 6, 21, 36, TimeSpan.Zero), first.PublishedAt);
        Assert.StartsWith("Background\n\nFirst paragraph with a relative link and entities—decoded & kept.\n\nSecond\nline\n\nOne\nTwo", first.Text);
        Assert.DoesNotContain("alert", first.Text);
        Assert.DoesNotContain("color", first.Text);
        Assert.Equal(["https://news.example.com/related/1", "https://other.example.org/x"], first.Links);
        Assert.Null(first.ReplyToExternalId);
        Assert.False(first.ContextOnly);

        var second = Assert.Single(result.Items, i => i.Title == "Second story");
        Assert.Equal("https://news.example.com/articles/1002", second.ExternalId);
        Assert.Equal("HTML in an escaped description with a link.", second.Text);
        Assert.Equal(["https://news.example.com/more"], second.Links);
        Assert.True(second.NeedsFullText);

        var linkless = Assert.Single(result.Items, i => i.Title == "Linkless note");
        Assert.StartsWith("sha256:", linkless.ExternalId);
        Assert.Null(linkless.Url);
        Assert.False(linkless.NeedsFullText);
        Assert.Equal("Plain text body.\n\nSecond paragraph.", linkless.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 7, 0, 0, TimeSpan.Zero), linkless.PublishedAt);

        var dublinCore = Assert.Single(result.Items, i => i.Title == "Dublin Core dated");
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 20, 30, 0, TimeSpan.Zero), dublinCore.PublishedAt);

        var undated = Assert.Single(result.Items, i => i.Title == "Undated");
        Assert.Equal(FakePluginHost.DefaultNow, undated.PublishedAt);
    }

    [Fact]
    public async Task Hash_identifier_is_stable_across_fetches()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("rss20-content.xml")));
        using var _ = host;

        var first = await plugin.FetchAsync(Source(), Request(), Ct);
        host.Time.Advance(TimeSpan.FromHours(1));
        var second = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal(
            first.Items.Single(i => i.Title == "Linkless note").ExternalId,
            second.Items.Single(i => i.Title == "Linkless note").ExternalId);
    }

    [Fact]
    public async Task Maps_atom_entries()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("atom.xml"), "application/atom+xml"));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal(2, result.Items.Count);
        var html = result.Items[0];
        Assert.Equal("tag:blog.example.net,2026:1", html.ExternalId);
        Assert.Equal("Hello world & friends", html.Title);
        Assert.Equal("https://blog.example.net/posts/hello", html.Url);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), html.PublishedAt);
        Assert.Equal("The full post body, long enough to beat the summary, with notes.\n\nSecond paragraph.", html.Text);
        Assert.Equal(["https://blog.example.net/posts/notes"], html.Links);

        var xhtml = result.Items[1];
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 11, 0, 0, TimeSpan.Zero), xhtml.PublishedAt);
        Assert.Equal("Rich XHTML content & a reference.\n\nAnother paragraph.", xhtml.Text);
        Assert.Equal(["https://example.org/ref"], xhtml.Links);
    }

    [Theory]
    [InlineData("rss10.rdf", "RDF item", "https://rdf.example.com/item/1", "2026-12-03T08:15:00Z")]
    [InlineData("rss091.xml", "Vintage item", "https://old.example.com/vintage", "2026-12-03T02:45:00Z")]
    [InlineData("json-feed.json", "JSON item", "https://json.example.org/posts/1", "2026-12-03T06:30:00Z")]
    public async Task Reads_other_feed_formats(string sample, string title, string url, string published)
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes(sample), null));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        var item = Assert.Single(result.Items);
        Assert.Equal(title, item.Title);
        Assert.Equal(url, item.Url);
        Assert.Equal(DateTimeOffset.Parse(published, System.Globalization.CultureInfo.InvariantCulture), item.PublishedAt);
        Assert.NotEmpty(item.Text);
    }

    [Fact]
    public async Task Koi8r_preview_feed_decodes_cyrillic_and_asks_for_full_text()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Encoded("preview-feed.xml", "koi8-r"), "text/xml"));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal(3, result.Items.Count);
        Assert.Equal("Выпуск файлового менеджера Звезда 3.0 с поддержкой вкладок", result.Items[0].Title);
        Assert.Contains("распространяется под лицензией GPLv3", result.Items[0].Text);
        Assert.Contains("ещё ожидается", result.Items[0].Text);
        Assert.All(result.Items, i => Assert.True(i.NeedsFullText));
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 6, 21, 36, TimeSpan.Zero), result.Items[0].PublishedAt);
    }

    [Fact]
    public async Task Koi8r_bytes_behind_a_wrong_utf8_header_are_still_decoded()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Encoded("preview-feed.xml", "koi8-r"), "text/xml; charset=utf-8"));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal("Релиз системы сборки Кирпич 1.2", result.Items[2].Title);
    }

    [Fact]
    public async Task Windows1251_feed_labelled_only_by_http_header()
    {
        var bytes = Samples.Encoded("preview-feed.xml", "windows-1251");
        var withoutDeclaration = bytes.AsSpan(bytes.AsSpan().IndexOf((byte)'\n') + 1).ToArray();
        var (plugin, host) = await CreateAsync(Serving(withoutDeclaration, "application/rss+xml; charset=\"windows-1251\""));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal("Уязвимость в библиотеке разбора изображений позволяет выполнить код", result.Items[1].Title);
    }

    [Fact]
    public async Task Utf8_feed_behind_a_wrong_windows1251_header_stays_utf8()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Encoded("preview-feed.xml", "utf-8"), "text/xml; charset=windows-1251"));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal("Выпуск файлового менеджера Звезда 3.0 с поддержкой вкладок", result.Items[0].Title);
    }

    [Fact]
    public async Task Telegram_like_posts_do_not_ask_for_full_text()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("telegram-feed.xml")));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Equal(3, result.Items.Count);
        Assert.All(result.Items, i => Assert.False(i.NeedsFullText, i.Title));
        var tram = result.Items[0];
        Assert.Equal("https://t.me/citynews_example/2001", tram.ExternalId);
        Assert.StartsWith("Городской совет утвердил новый маршрут трамвая — линия откроется весной\n\nТрамвай свяжет вокзал", tram.Text);
        Assert.Equal(["https://city.example/tram"], tram.Links);
        Assert.Contains("https://t.me/citynews_example/1990", result.Items[2].Links);
    }

    [Theory]
    [InlineData("always", true)]
    [InlineData("never", false)]
    public async Task Full_text_mode_setting_is_applied(string mode, bool expected)
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("telegram-feed.xml")));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(fullText: mode), Request(), Ct);

        Assert.All(result.Items, i => Assert.Equal(expected, i.NeedsFullText));
    }

    [Fact]
    public async Task Undeclared_html_entities_and_bare_ampersands_are_repaired()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("broken-entities.xml")));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        var item = Assert.Single(result.Items);
        Assert.Equal("Fish & chips — the AT&T story", item.Title);
        Assert.Equal("https://handmade.example/item?id=1&page=2", item.Url);
        Assert.Equal("Text with an undeclared entity … and a &bogus; one.", item.Text);
    }

    [Fact]
    public async Task Items_are_filtered_by_not_before_sorted_newest_first_and_capped()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("rss20-content.xml")));
        using var _ = host;

        var notBefore = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        var result = await plugin.FetchAsync(Source(), Request(notBefore: notBefore, maxItems: 3), Ct);

        Assert.Equal(["Undated", "Second story", "Linkless note"], result.Items.Select(i => i.Title));
    }

    [Fact]
    public async Task Items_after_the_end_of_a_period_are_left_out()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("rss20-content.xml")));
        using var _ = host;

        var request = Request(notBefore: new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero)) with
        {
            NotAfter = new DateTimeOffset(2026, 12, 3, 7, 0, 0, TimeSpan.Zero),
        };
        var result = await plugin.FetchAsync(Source(), request, Ct);

        Assert.Equal(["Linkless note", "Tom & Jerry’s comeback", "Dublin Core dated"], result.Items.Select(i => i.Title));
    }

    [Fact]
    public async Task Cursor_records_newest_dated_item_and_validators()
    {
        var handler = Serving(Samples.Bytes("rss20-content.xml"), "application/rss+xml", ("ETag", "W/\"abc\""), ("Last-Modified", "Thu, 03 Dec 2026 09:30:00 GMT"));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(maxItems: 1), Ct);

        using var json = JsonDocument.Parse(result.NewCursor!);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal(FeedUrl, root.GetProperty("url").GetString());
        // The undated item (fetched "now") does not move the cursor; the newest dated one does.
        Assert.Equal("2026-12-03T08:00:00Z", root.GetProperty("newest").GetString());
        Assert.Equal("W/\"abc\"", root.GetProperty("etag").GetString());
        Assert.Equal("Thu, 03 Dec 2026 09:30:00 GMT", root.GetProperty("lastModified").GetString());
    }

    [Fact]
    public async Task Cursor_window_keeps_six_hours_of_overlap()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("rss20-content.xml")));
        using var _ = host;
        var cursor = new FeedCursor(FeedUrl, new DateTimeOffset(2026, 12, 3, 13, 30, 0, TimeSpan.Zero), null, null).Serialize();

        var result = await plugin.FetchAsync(Source(), Request(cursor), Ct);

        // Newer than 07:30: the 08:00 item and the undated one; the 07:00 item is outside the overlap.
        Assert.Equal(["Undated", "Second story"], result.Items.Select(i => i.Title));
        using var json = JsonDocument.Parse(result.NewCursor!);
        Assert.Equal("2026-12-03T13:30:00Z", json.RootElement.GetProperty("newest").GetString());
    }

    [Fact]
    public async Task Future_dates_do_not_push_the_cursor_past_now()
    {
        var feed = """
            <rss version="2.0"><channel><title>F</title><link>https://f.example/</link>
            <item><title>Future</title><link>https://f.example/1</link><pubDate>Fri, 01 Jan 2027 00:00:00 GMT</pubDate></item>
            </channel></rss>
            """;
        var (plugin, host) = await CreateAsync(Serving(System.Text.Encoding.UTF8.GetBytes(feed)));
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(), Ct);

        Assert.Single(result.Items);
        using var json = JsonDocument.Parse(result.NewCursor!);
        Assert.Equal("2026-12-03T12:00:00Z", json.RootElement.GetProperty("newest").GetString());
    }

    [Fact]
    public async Task Not_modified_returns_nothing_and_keeps_the_cursor()
    {
        var handler = new FakeHttpHandler(_ => Samples.Status(HttpStatusCode.NotModified));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;
        var cursor = new FeedCursor(FeedUrl, FakePluginHost.DefaultNow, "\"v42\"", "Thu, 03 Dec 2026 09:30:00 GMT").Serialize();

        var result = await plugin.FetchAsync(Source(), Request(cursor), Ct);

        Assert.Empty(result.Items);
        Assert.Null(result.NewCursor);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("\"v42\"", request.Header("If-None-Match"));
        Assert.Equal("Thu, 03 Dec 2026 09:30:00 GMT", request.Header("If-Modified-Since"));
        Assert.NotNull(request.Header("Accept"));
        Assert.NotNull(request.Header("User-Agent"));
    }

    [Fact]
    public async Task Etag_from_one_fetch_is_sent_with_the_next()
    {
        var calls = 0;
        var handler = new FakeHttpHandler(_ => ++calls == 1
            ? Samples.Ok(Samples.Bytes("telegram-feed.xml"), "application/rss+xml", ("ETag", "\"first\""))
            : Samples.Status(HttpStatusCode.NotModified));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        var first = await plugin.FetchAsync(Source(), Request(), Ct);
        var second = await plugin.FetchAsync(Source(), Request(first.NewCursor), Ct);

        Assert.Null(handler.Requests[0].Header("If-None-Match"));
        Assert.Equal("\"first\"", handler.Requests[1].Header("If-None-Match"));
        Assert.Empty(second.Items);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"v\":99,\"newest\":\"2030-01-01T00:00:00Z\"}")]
    [InlineData("{\"v\":1,\"url\":\"https://other.example/feed\",\"newest\":\"2030-01-01T00:00:00Z\",\"etag\":\"x\"}")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"v\":\"1\",\"v\":1}")]
    public async Task Garbage_or_foreign_cursor_is_ignored(string cursor)
    {
        var handler = Serving(Samples.Bytes("telegram-feed.xml"));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        var result = await plugin.FetchAsync(Source(), Request(cursor), Ct);

        Assert.Equal(3, result.Items.Count);
        Assert.Null(handler.Requests[0].Header("If-None-Match"));
        Assert.NotNull(result.NewCursor);
    }

    [Fact]
    public async Task Server_error_throws_with_the_address()
    {
        var (plugin, host) = await CreateAsync(new FakeHttpHandler(_ => Samples.Status(HttpStatusCode.InternalServerError)));
        using var _ = host;

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => plugin.FetchAsync(Source(), Request(), Ct));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Contains(FeedUrl, error.Message);
        Assert.Contains("500", error.Message);
    }

    [Fact]
    public async Task Network_failure_names_the_feed()
    {
        var handler = new FakeHttpHandler((_, _) => Task.FromException<HttpResponseMessage>(
            new HttpRequestException("No such host is known.", new IOException("dns"))));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => plugin.FetchAsync(Source(), Request(), Ct));

        Assert.Contains(FeedUrl, error.Message);
        Assert.Contains("No such host", error.Message);
    }

    [Fact]
    public async Task Html_instead_of_a_feed_throws()
    {
        var (plugin, host) = await CreateAsync(Serving(Samples.Bytes("page-with-alternates.html"), "text/html"));
        using var _ = host;

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => plugin.FetchAsync(Source(), Request(), Ct));

        Assert.Contains(FeedUrl, error.Message);
    }

    [Fact]
    public async Task Slow_server_times_out_after_150_seconds()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Samples.Status(HttpStatusCode.OK);
        });
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        var fetch = plugin.FetchAsync(Source(), Request(), Ct);
        host.Time.Advance(TimeSpan.FromSeconds(149));
        Assert.False(fetch.IsCompleted);
        host.Time.Advance(TimeSpan.FromSeconds(2));

        var error = await Assert.ThrowsAsync<TimeoutException>(() => fetch);
        Assert.Contains(FeedUrl, error.Message);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_timeout()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Samples.Status(HttpStatusCode.OK);
        });
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var fetch = plugin.FetchAsync(Source(), Request(), cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch);
    }

    [Fact]
    public async Task Address_without_scheme_gets_https()
    {
        var handler = Serving(Samples.Bytes("telegram-feed.xml"));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        await plugin.FetchAsync(Source("news.example.com/feed.xml"), Request(), Ct);

        Assert.Equal(new Uri(FeedUrl), handler.Requests[0].Url);
    }

    [Fact]
    public async Task Missing_address_throws()
    {
        var (plugin, host) = await CreateAsync(Serving([]));
        using var _ = host;

        await Assert.ThrowsAsync<InvalidOperationException>(() => plugin.FetchAsync(Source(""), Request(), Ct));
    }

    [Fact]
    public async Task Logs_do_not_contain_response_headers_or_credentials()
    {
        var handler = Serving(Samples.Bytes("telegram-feed.xml"), "application/rss+xml", ("ETag", "\"secret-etag\""), ("Set-Cookie", "session=secret-cookie"));
        var (plugin, host) = await CreateAsync(handler);
        using var _ = host;

        await plugin.FetchAsync(Source("https://user:password@news.example.com/feed.xml"), Request(), Ct);

        Assert.NotEmpty(host.Log.Entries);
        Assert.All(host.Log.Entries, e =>
        {
            Assert.DoesNotContain("secret", e.Message);
            Assert.DoesNotContain("password", e.Message);
        });
    }

    [Fact]
    public async Task Fetch_before_initialize_throws()
    {
        var plugin = new RssSourcePlugin();

        await Assert.ThrowsAsync<InvalidOperationException>(() => plugin.FetchAsync(Source(), Request(), Ct));
    }
}
