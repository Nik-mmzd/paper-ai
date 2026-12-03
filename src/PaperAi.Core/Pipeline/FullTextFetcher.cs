using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Xml.XPath;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Io;
using AngleSharp.XPath;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Sources;
using PaperAi.Core.Text;
using PaperAi.Plugins;
using SmartReader;

namespace PaperAi.Core.Pipeline;

/// <summary>What became of an article download.</summary>
public enum FullTextOutcome
{
    /// <summary>The article text was extracted.</summary>
    Ok,
    /// <summary>The page has no readable article.</summary>
    NoArticle,
    /// <summary>The site answered with an anti-bot check that only a browser running its script can pass.</summary>
    Blocked,
}

/// <summary>Result of an article download.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Text">The article text for <see cref="FullTextOutcome.Ok"/>.</param>
/// <param name="PluginId">The article plugin that delivered the page, or <c>null</c> when the core read it itself.</param>
public sealed record FullTextResult(FullTextOutcome Outcome, string? Text = null, string? PluginId = null)
{
    public static FullTextResult NoArticle { get; } = new(FullTextOutcome.NoArticle);
    public static FullTextResult Blocked { get; } = new(FullTextOutcome.Blocked);
}

/// <summary>Downloads an article and extracts its main text.</summary>
public interface IFullTextFetcher
{
    /// <summary>
    /// Downloads the page and extracts the article; when that fails, asks the article plugins. Network errors throw,
    /// so that the next run tries again.
    /// </summary>
    /// <param name="url">Address of the article.</param>
    /// <param name="exclude">XPath expressions of page parts to drop before extraction (see <c>CoreSourceSettings.FullTextExclude</c>).</param>
    /// <param name="ct">Cancellation.</param>
    Task<FullTextResult> FetchAsync(string url, IReadOnlyList<string> exclude, CancellationToken ct);
}

/// <summary>
/// Article extraction with SmartReader. The page encoding is detected like a browser does
/// (BOM, Content-Type, then <c>&lt;meta charset&gt;</c>), so legacy encodings such as KOI8-R work. Pages the core
/// cannot read itself are asked from <see cref="IArticlePlugin"/>s, if the user installed any.
/// </summary>
public sealed class FullTextFetcher(HttpClient http, ILogger<FullTextFetcher> logger, ISourceCatalog? catalog = null) : IFullTextFetcher
{
    /// <summary>Longest article text kept in the cache; the model gets less (see the collection limits).</summary>
    public const int MaxStoredChars = 50_000;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PluginTimeout = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, bool> _reported = new(StringComparer.OrdinalIgnoreCase);

    static FullTextFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <inheritdoc />
    public async Task<FullTextResult> FetchAsync(string url, IReadOnlyList<string> exclude, CancellationToken ct)
    {
        var own = await FetchOwnAsync(url, exclude, ct);
        if (own.Problem is not { } problem)
            return own.Result;

        if (await AskPluginsAsync(url, problem, exclude, ct) is { } viaPlugin)
            return viaPlugin;

        if (own.Refusal is not null)
            throw own.Refusal;
        if (own.Guard is not null && _reported.TryAdd(new Uri(url).Host, true))
        {
            logger.LogWarning(
                "{Host} answers with an anti-bot check ({Guard}) that only a browser can pass; its articles are not downloaded and the text from the source is used",
                new Uri(url).Host, own.Guard);
        }

        return own.Result;
    }

    /// <summary>Whether an XPath expression can be used to drop page parts; returns the reason when it cannot.</summary>
    public static string? CheckExpression(string expression)
    {
        try
        {
            XPathExpression.Compile(expression);
            return null;
        }
        catch (XPathException e)
        {
            return e.Message;
        }
    }

    /// <summary>Splits the stored setting into expressions: one per line, blank lines ignored.</summary>
    public static IReadOnlyList<string> ParseExpressions(string? setting) =>
        (setting ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>The core's own download.</summary>
    /// <returns>The result; the problem to tell article plugins, or <c>null</c> on success; the anti-bot service;
    /// for a refusal by the site, the error to throw when no plugin helps.</returns>
    private async Task<(FullTextResult Result, ArticleProblem? Problem, string? Guard, Exception? Refusal)> FetchOwnAsync(
        string url, IReadOnlyList<string> exclude, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        using var request = new HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "text/html";
        var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? url;

        if (!response.IsSuccessStatusCode)
        {
            var refusal = new HttpRequestException($"HTTP {(int)response.StatusCode} for {url}", null, response.StatusCode);
            // Anti-bot services often answer 403 or 503 with their check page.
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            {
                var body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                using var page = await ParseAsync(new MemoryStream(body), contentType, finalUrl, timeout.Token);
                if (page is not null && AntiBotPage.Detect(page, body.Length) is { } service)
                    return (FullTextResult.Blocked, ArticleProblem.Blocked, service, null);
                return (FullTextResult.NoArticle, ArticleProblem.Refused, null, refusal);
            }

            throw refusal;
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogDebug("Skipping full text of {Url}: content type {MediaType}", url, mediaType);
            return (FullTextResult.NoArticle, null, null, null);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        using var html = await ParseAsync(new MemoryStream(bytes), contentType, finalUrl, timeout.Token);
        if (html is null)
            return (FullTextResult.NoArticle, ArticleProblem.NoArticle, null, null);
        if (AntiBotPage.Detect(html, bytes.Length) is { } guard)
            return (FullTextResult.Blocked, ArticleProblem.Blocked, guard, null);

        var result = Extract(html, exclude, finalUrl);
        return (result, result.Outcome == FullTextOutcome.Ok ? null : ArticleProblem.NoArticle, null, null);
    }

    /// <summary>Asks the article plugins in turn; the first page with a readable article wins.</summary>
    private async Task<FullTextResult?> AskPluginsAsync(string url, ArticleProblem problem, IReadOnlyList<string> exclude, CancellationToken ct)
    {
        var plugins = catalog?.ArticlePlugins ?? [];
        if (plugins.Count == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        foreach (var plugin in plugins)
        {
            ArticlePage? page;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(PluginTimeout);
                page = await plugin.GetPageAsync(new ArticleRequest(uri, problem), timeout.Token);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Article plugin {PluginId} failed on {Url}: {Error}", plugin.Info.Id, url, e.Message);
                continue;
            }

            if (page is null || string.IsNullOrWhiteSpace(page.Html))
                continue;

            var pageUrl = (page.FinalUrl ?? uri).ToString();
            using var html = await ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(page.Html)), "text/html; charset=utf-8", pageUrl, ct);
            if (html is null || AntiBotPage.Detect(html, Encoding.UTF8.GetByteCount(page.Html)) is not null)
            {
                logger.LogInformation("Article plugin {PluginId} returned no usable page for {Url}", plugin.Info.Id, url);
                continue;
            }

            var result = Extract(html, exclude, pageUrl);
            if (result.Outcome == FullTextOutcome.Ok)
            {
                logger.LogDebug("Article {Url} read through plugin {PluginId}", url, plugin.Info.Id);
                return result with { PluginId = plugin.Info.Id };
            }
        }

        return null;
    }

    private static async Task<IHtmlDocument?> ParseAsync(Stream content, string contentType, string url, CancellationToken ct)
    {
        var context = BrowsingContext.New(Configuration.Default);
        var document = await context.OpenAsync(
            res => res.Content(content).Address(url).Header(HeaderNames.ContentType, contentType), ct);
        if (document is IHtmlDocument html)
            return html;
        document.Dispose();
        return null;
    }

    private FullTextResult Extract(IHtmlDocument html, IReadOnlyList<string> exclude, string url)
    {
        RemoveExcluded(html, exclude, url);
        var article = new Reader(url, html).GetArticle();
        if (!article.IsReadable || string.IsNullOrWhiteSpace(article.Content))
            return FullTextResult.NoArticle;

        var text = HtmlText.ToText(article.Content);
        if (text.Length < 200)
            return FullTextResult.NoArticle;
        return new FullTextResult(FullTextOutcome.Ok, text.Length > MaxStoredChars ? TextTools.Truncate(text, MaxStoredChars) : text);
    }

    private void RemoveExcluded(IHtmlDocument html, IReadOnlyList<string> exclude, string url)
    {
        if (html.DocumentElement is not { } root)
            return;
        foreach (var expression in exclude)
        {
            List<INode> nodes;
            try
            {
                nodes = root.SelectNodes(expression);
            }
            catch (Exception e) when (e is XPathException or InvalidOperationException or ArgumentException)
            {
                logger.LogWarning("XPath expression {Expression} skipped for {Url}: {Error}", expression, url, e.Message);
                continue;
            }

            foreach (var node in nodes)
            {
                // Attributes and text selected by the expression go together with their element.
                var target = node as IElement ?? node.Parent;
                target?.Parent?.RemoveChild(target);
            }
        }
    }
}

/// <summary>Recognises pages of anti-bot services that stand in for the real page until a browser runs their script.</summary>
public static class AntiBotPage
{
    // Such pages are small; a real article that merely mentions a service is much larger.
    private const int MaxSize = 40_000;

    private static readonly (string Marker, string Name)[] Markers =
    [
        // Only what the stand-in pages themselves carry: services also put their scripts into ordinary pages.
        ("<js-challenge-loader", "ServicePipe"),
        ("_cf_chl_opt", "Cloudflare"),
        ("/.well-known/ddos-guard/", "DDoS-Guard"),
        ("__qrator", "Qrator"),
        ("id=\"anubis_challenge\"", "Anubis"),
        ("/.within.website/x/cmd/anubis/", "Anubis"),
    ];

    /// <summary>Returns the name of the anti-bot service, or <c>null</c> for an ordinary page.</summary>
    public static string? Detect(IHtmlDocument page, int size)
    {
        if (size > MaxSize || page.DocumentElement is null)
            return null;
        var markup = page.DocumentElement.OuterHtml;
        foreach (var (marker, name) in Markers)
        {
            if (markup.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return null;
    }
}
