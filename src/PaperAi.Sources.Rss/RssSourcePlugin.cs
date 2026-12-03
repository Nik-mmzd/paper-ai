using System.Runtime.CompilerServices;
using AngleSharp.Html.Parser;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss;

/// <summary>
/// Built-in source for RSS 0.9x/1.0/2.0, Atom and JSON Feed addresses. Uses conditional GET,
/// detects the text encoding itself and marks preview-only items for full-text download.
/// </summary>
public sealed class RssSourcePlugin : ISourcePlugin
{
    /// <summary>Key of the feed address in the source settings.</summary>
    public const string UrlKey = "url";

    /// <summary>Key of the full-text mode (<c>auto</c>, <c>always</c>, <c>never</c>) in the source settings.</summary>
    public const string FullTextKey = "fullText";

    /// <summary>
    /// Items up to this much older than the newest one already seen are fetched again, so that
    /// items published with a backdated time are not lost. The core drops repeats by identifier.
    /// </summary>
    internal static readonly TimeSpan CursorOverlap = TimeSpan.FromHours(6);

    private static readonly HashSet<string> FeedLinkTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/rss+xml", "application/atom+xml", "application/feed+json",
    };

    private static readonly SettingsSchema SourceSchema = new(
    [
        new SettingField(UrlKey, SettingKind.Url, LocalizedText.EnRu("Feed address", "Адрес ленты"))
        {
            Required = true,
            Placeholder = "https://example.com/feed.xml",
        },
        new SettingField(FullTextKey, SettingKind.Choice, LocalizedText.EnRu("Download full articles", "Скачивать полные статьи"))
        {
            DefaultValue = "auto",
            Help = LocalizedText.EnRu(
                "Automatically: only when the feed gives a short preview instead of the whole article.",
                "Автоматически — только если лента даёт короткий анонс вместо всей статьи."),
            Choices =
            [
                new SettingChoice("auto", LocalizedText.EnRu("Automatically", "Автоматически")),
                new SettingChoice("always", LocalizedText.EnRu("Always", "Всегда")),
                new SettingChoice("never", LocalizedText.EnRu("Never", "Никогда")),
            ],
        },
        new SettingField(CoreSourceSettings.FullTextExclude, SettingKind.Multiline,
            LocalizedText.EnRu("Remove from articles (XPath)", "Убрать из статей (XPath)"))
        {
            Help = LocalizedText.EnRu(
                "For downloaded articles: page parts to drop before the text is taken, one XPath expression per line. For example, reader comments that follow an anchor: //a[@name='comments']/following::*. Applies to articles downloaded after the change.",
                "Для скачанных статей: части страницы, которые нужно выбросить до извлечения текста, по одному выражению XPath в строке. Например, комментарии читателей после якоря: //a[@name='comments']/following::*. Действует на статьи, скачанные после изменения."),
            Placeholder = "//div[@id='comments']",
        },
    ]);

    private IPluginHost? _host;

    /// <inheritdoc />
    public PluginInfo Info { get; } = new("rss", LocalizedText.EnRu("RSS and Atom feeds", "Ленты RSS и Atom"), "1.0",
        LocalizedText.EnRu(
            "News feeds of sites and blogs, including JSON Feed. Type the address of a site and Paper AI finds its feed.",
            "Ленты новостей сайтов и блогов, в том числе JSON Feed. Введите адрес сайта, и Paper AI найдёт его ленту."));

    /// <inheritdoc />
    public SettingsSchema PluginSettings => SettingsSchema.Empty;

    /// <inheritdoc />
    public SettingsSchema SourceSettings => SourceSchema;

    /// <inheritdoc />
    public Task InitializeAsync(IPluginHost host, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<AuthState> GetAuthStateAsync(CancellationToken ct) => Task.FromResult(AuthState.NotRequired);

    /// <inheritdoc />
    public Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct) => Task.FromResult(AuthStep.Done());

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The source has no valid http(s) address.</exception>
    /// <exception cref="HttpRequestException">The download failed or the server answered with an error status.</exception>
    /// <exception cref="TimeoutException">The server did not answer in time.</exception>
    /// <exception cref="InvalidDataException">The response is not a feed.</exception>
    public async Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        var host = RequireHost();

        var url = ParseAddress(source.Settings.Get(UrlKey))
                  ?? throw new InvalidOperationException($"Source \"{source.Name}\" has no valid feed address.");
        var display = FeedHttp.Display(url);
        var mode = FullTextHeuristic.ParseMode(source.Settings.Get(FullTextKey));
        var cursor = FeedCursor.Parse(request.Cursor, display);

        var response = await new FeedHttp(host)
            .GetAsync(url, FeedHttp.FeedAccept, cursor.ETag, cursor.LastModified, ct)
            .ConfigureAwait(false);

        if (response.NotModified)
        {
            host.Logger.Log(PluginLogLevel.Debug, $"Feed {display} is not modified since the last fetch.");
            return new FetchResult([], null);
        }

        var (text, encoding) = FeedDecoder.Decode(response.Body, response.Charset);
        if (text.Contains('\uFFFD', StringComparison.Ordinal))
            host.Logger.Log(PluginLogLevel.Debug, $"Feed {display} has bytes that are invalid in {encoding.WebName}; they were replaced.");

        var feed = FeedTextParser.Parse(text, display);
        var now = host.TimeProvider.GetUtcNow();
        var mapped = FeedItemMapper.Map(feed, response.FinalUrl, mode, now);

        var newest = cursor.Newest;
        foreach (var item in mapped)
        {
            if (!item.HasDate)
                continue;

            // A date in the future must not push the cursor past items that are yet to come.
            var time = item.Item.PublishedAt < now ? item.Item.PublishedAt : now;
            if (newest is null || time > newest)
                newest = time;
        }

        var overlapStart = cursor.Newest - CursorOverlap;
        var items = mapped
            .Select(m => m.Item)
            .Where(i => i.PublishedAt >= request.NotBefore && (request.NotAfter is not { } notAfter || i.PublishedAt <= notAfter)
                && (overlapStart is null || i.PublishedAt > overlapStart))
            .OrderByDescending(i => i.PublishedAt)
            .DistinctBy(i => i.ExternalId, StringComparer.Ordinal)
            .Take(Math.Max(0, request.MaxItems))
            .ToList();

        var newCursor = new FeedCursor(display, newest, response.ETag, response.LastModified).Serialize();
        host.Logger.Log(
            PluginLogLevel.Debug,
            $"Feed {display}: {mapped.Count} items in the feed, {items.Count} returned, decoded as {encoding.WebName}.");

        return new FetchResult(items, newCursor);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The query must look like an address. A feed address yields that feed; a web page yields the
    /// feeds it announces with <c>&lt;link rel="alternate"&gt;</c>. Anything else yields nothing.
    /// </remarks>
    public async IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, [EnumeratorCancellation] CancellationToken ct)
    {
        var host = RequireHost();
        var address = ParseAddress(query);
        if (address is null)
            yield break;

        var candidates = await FindFeedsAsync(host, address, ct).ConfigureAwait(false);
        foreach (var candidate in candidates)
            yield return candidate;
    }

    /// <summary>
    /// Accepts an absolute http(s) address, or a bare one such as <c>example.com/feed</c> to which
    /// <c>https://</c> is added. Returns <c>null</c> for anything else.
    /// </summary>
    internal static Uri? ParseAddress(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Any(char.IsWhiteSpace))
            return null;

        if (text.Contains("://", StringComparison.Ordinal))
            return Uri.TryCreate(text, UriKind.Absolute, out var absolute) && IsWebAddress(absolute) ? absolute : null;

        // Without a scheme, "name@host" is more likely an e-mail address than credentials.
        return Uri.TryCreate("https://" + text, UriKind.Absolute, out var guessed)
               && IsWebAddress(guessed)
               && guessed.UserInfo.Length == 0
               && guessed.Host.Contains('.', StringComparison.Ordinal)
               && !guessed.Host.StartsWith('.') && !guessed.Host.EndsWith('.')
            ? guessed
            : null;
    }

    private static bool IsWebAddress(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;

    private static async Task<IReadOnlyList<SourceCandidate>> FindFeedsAsync(IPluginHost host, Uri address, CancellationToken ct)
    {
        try
        {
            var response = await new FeedHttp(host)
                .GetAsync(address, FeedHttp.PageAccept, etag: null, lastModified: null, ct)
                .ConfigureAwait(false);
            var (text, _) = FeedDecoder.Decode(response.Body, response.Charset);

            if (FeedTextParser.TryParse(text, out var feed) && feed is not null)
            {
                var title = FeedItemMapper.CleanTitle(feed.Title, isHtml: false) ?? address.Host;
                return [Candidate(title, address)];
            }

            if (!HtmlContent.LooksLikeHtml(text))
                return [];

            return FindAlternateLinks(text, response.FinalUrl);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            host.Logger.Log(PluginLogLevel.Debug, $"No feed found at {FeedHttp.Display(address)}: {e.Message}");
            return [];
        }
    }

    /// <summary>Feeds announced by a web page with <c>&lt;link rel="alternate" type="application/rss+xml"&gt;</c> and the like.</summary>
    internal static IReadOnlyList<SourceCandidate> FindAlternateLinks(string html, Uri pageUrl)
    {
        var document = new HtmlParser().ParseDocument(html);
        var baseUrl = HtmlContent.ResolveHttp(document.QuerySelector("base[href]")?.GetAttribute("href"), pageUrl) ?? pageUrl;
        var pageTitle = FeedItemMapper.CleanTitle(document.Title, isHtml: false);

        var candidates = new List<SourceCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in document.QuerySelectorAll("link[rel][href]"))
        {
            var rel = link.GetAttribute("rel") ?? "";
            var isAlternate = rel.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Any(r => r.Equals("alternate", StringComparison.OrdinalIgnoreCase));
            var type = (link.GetAttribute("type") ?? "").Split(';')[0].Trim();
            if (!isAlternate || !FeedLinkTypes.Contains(type))
                continue;

            var feedUrl = HtmlContent.ResolveHttp(link.GetAttribute("href"), baseUrl);
            if (feedUrl is null || !seen.Add(feedUrl.AbsoluteUri))
                continue;

            var title = FeedItemMapper.CleanTitle(link.GetAttribute("title"), isHtml: false) ?? pageTitle ?? feedUrl.Host;
            candidates.Add(Candidate(title, feedUrl));
        }

        return candidates;
    }

    private static SourceCandidate Candidate(string title, Uri feedUrl) =>
        new(title, feedUrl.AbsoluteUri, new SettingsValues([new KeyValuePair<string, string?>(UrlKey, feedUrl.AbsoluteUri)]));

    private IPluginHost RequireHost() =>
        _host ?? throw new InvalidOperationException("The plugin is not initialized; call InitializeAsync first.");
}
