using System.Collections.Concurrent;
using System.Text;
using System.Xml.XPath;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Io;
using AngleSharp.XPath;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Text;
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
public sealed record FullTextResult(FullTextOutcome Outcome, string? Text = null)
{
    public static FullTextResult NoArticle { get; } = new(FullTextOutcome.NoArticle);
    public static FullTextResult Blocked { get; } = new(FullTextOutcome.Blocked);
}

/// <summary>Downloads an article and extracts its main text.</summary>
public interface IFullTextFetcher
{
    /// <summary>
    /// Downloads the page and extracts the article. Network errors throw, so that the next run tries again.
    /// </summary>
    /// <param name="url">Address of the article.</param>
    /// <param name="exclude">XPath expressions of page parts to drop before extraction (see <c>CoreSourceSettings.FullTextExclude</c>).</param>
    /// <param name="ct">Cancellation.</param>
    Task<FullTextResult> FetchAsync(string url, IReadOnlyList<string> exclude, CancellationToken ct);
}

/// <summary>
/// Article extraction with SmartReader. The page encoding is detected like a browser does
/// (BOM, Content-Type, then <c>&lt;meta charset&gt;</c>), so legacy encodings such as KOI8-R work.
/// </summary>
public sealed class FullTextFetcher(HttpClient http, ILogger<FullTextFetcher> logger) : IFullTextFetcher
{
    /// <summary>Longest article text kept in the cache; the model gets less (see the collection limits).</summary>
    public const int MaxStoredChars = 50_000;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<string, bool> _reported = new(StringComparer.OrdinalIgnoreCase);

    static FullTextFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <inheritdoc />
    public async Task<FullTextResult> FetchAsync(string url, IReadOnlyList<string> exclude, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        using var request = new HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} for {url}");

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogDebug("Skipping full text of {Url}: content type {MediaType}", url, mediaType);
            return FullTextResult.NoArticle;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "text/html";
        var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? url;

        var context = BrowsingContext.New(Configuration.Default);
        using var document = await context.OpenAsync(
            res => res.Content(new MemoryStream(bytes)).Address(finalUrl).Header(HeaderNames.ContentType, contentType),
            timeout.Token);
        if (document is not IHtmlDocument html)
            return FullTextResult.NoArticle;

        if (AntiBotPage.Detect(html, bytes.Length) is { } guard)
        {
            var host = new Uri(finalUrl).Host;
            if (_reported.TryAdd(host, true))
            {
                logger.LogWarning(
                    "{Host} answers with an anti-bot check ({Guard}) that only a browser can pass; its articles are not downloaded and the text from the source is used",
                    host, guard);
            }

            return FullTextResult.Blocked;
        }

        RemoveExcluded(html, exclude, finalUrl);

        var reader = new Reader(finalUrl, html);
        var article = reader.GetArticle();
        if (!article.IsReadable || string.IsNullOrWhiteSpace(article.Content))
            return FullTextResult.NoArticle;

        var text = HtmlText.ToText(article.Content);
        if (text.Length < 200)
            return FullTextResult.NoArticle;
        return new FullTextResult(FullTextOutcome.Ok, text.Length > MaxStoredChars ? TextTools.Truncate(text, MaxStoredChars) : text);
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
