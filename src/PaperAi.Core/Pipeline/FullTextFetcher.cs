using System.Text;
using AngleSharp;
using AngleSharp.Html.Dom;
using AngleSharp.Io;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Text;
using SmartReader;

namespace PaperAi.Core.Pipeline;

/// <summary>Downloads an article and extracts its main text.</summary>
public interface IFullTextFetcher
{
    /// <summary>Returns the article text, or <c>null</c> if the page has no readable article.</summary>
    Task<string?> FetchAsync(string url, CancellationToken ct);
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

    static FullTextFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <inheritdoc />
    public async Task<string?> FetchAsync(string url, CancellationToken ct)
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
            return null;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "text/html";
        var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? url;

        var context = BrowsingContext.New(Configuration.Default);
        using var document = await context.OpenAsync(
            res => res.Content(new MemoryStream(bytes)).Address(finalUrl).Header(HeaderNames.ContentType, contentType),
            timeout.Token);
        if (document is not IHtmlDocument html)
            return null;

        var reader = new Reader(finalUrl, html);
        var article = reader.GetArticle();
        if (!article.IsReadable || string.IsNullOrWhiteSpace(article.Content))
            return null;

        var text = HtmlText.ToText(article.Content);
        if (text.Length < 200)
            return null;
        return text.Length > MaxStoredChars ? TextTools.Truncate(text, MaxStoredChars) : text;
    }
}
