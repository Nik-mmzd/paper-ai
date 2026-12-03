using System.Net;
using System.Text.RegularExpressions;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss;

/// <summary>A downloaded feed or page.</summary>
/// <param name="NotModified">The server answered 304; nothing else is set.</param>
/// <param name="Body">Response bytes.</param>
/// <param name="Charset">Raw <c>charset</c> parameter of <c>Content-Type</c>, if any.</param>
/// <param name="ETag">Raw <c>ETag</c> header, if any.</param>
/// <param name="LastModified">Raw <c>Last-Modified</c> header, if any.</param>
/// <param name="FinalUrl">Address after redirects.</param>
internal sealed record FeedResponse(bool NotModified, byte[] Body, string? Charset, string? ETag, string? LastModified, Uri FinalUrl);

/// <summary>
/// Downloads feeds through the host's shared <see cref="HttpClient"/>. Everything request-specific
/// (headers, timeout) is set per request; the client itself is never changed.
/// </summary>
internal sealed partial class FeedHttp(IPluginHost host)
{
    /// <summary>Some feeds, converters in particular, take most of a minute to answer.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(150);

    /// <summary>Upper bound on a response; real feeds stay far below it.</summary>
    public const int MaxResponseBytes = 32 * 1024 * 1024;

    public const string FeedAccept =
        "application/rss+xml, application/atom+xml, application/feed+json, application/rdf+xml;q=0.9, application/xml;q=0.9, text/xml;q=0.9, */*;q=0.8";

    public const string PageAccept =
        "application/rss+xml, application/atom+xml, application/feed+json, text/html;q=0.9, application/xhtml+xml;q=0.9, application/xml;q=0.8, */*;q=0.7";

    private const string UserAgent = "Mozilla/5.0 (compatible; PaperAi/1.0)";

    /// <summary>Sends a GET; conditional when <paramref name="etag"/> or <paramref name="lastModified"/> is given.</summary>
    /// <exception cref="HttpRequestException">Network failure or a status other than 2xx and 304.</exception>
    /// <exception cref="TimeoutException">No complete answer within <see cref="RequestTimeout"/>.</exception>
    /// <exception cref="InvalidDataException">The response is larger than <see cref="MaxResponseBytes"/>.</exception>
    public async Task<FeedResponse> GetAsync(Uri url, string accept, string? etag, string? lastModified, CancellationToken ct)
    {
        var display = Display(url);
        using var timeout = new CancellationTokenSource(RequestTimeout, host.TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", accept);
        if (host.HttpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        if (etag is not null)
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        if (lastModified is not null)
            request.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);

        try
        {
            using var response = await host.HttpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);

            var finalUrl = response.RequestMessage?.RequestUri ?? url;
            if (response.StatusCode == HttpStatusCode.NotModified)
                return new FeedResponse(true, [], null, null, null, finalUrl);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"The feed at {display} answered HTTP {(int)response.StatusCode} ({response.StatusCode}).",
                    null,
                    response.StatusCode);
            }

            var body = await ReadBodyAsync(response.Content, display, linked.Token).ConfigureAwait(false);
            return new FeedResponse(
                false,
                body,
                ExtractCharset(RawHeader(response.Content.Headers, "Content-Type")),
                RawHeader(response.Headers, "ETag"),
                RawHeader(response.Content.Headers, "Last-Modified"),
                finalUrl);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException($"The feed at {display} did not answer within {RequestTimeout.TotalSeconds:0} seconds.");
        }
        catch (HttpRequestException e) when (e.InnerException is not null || e.StatusCode is null)
        {
            // Network-level failure: name the feed, keep the cause.
            throw new HttpRequestException($"Could not download the feed at {display}: {e.Message}", e, e.StatusCode);
        }
    }

    /// <summary>The address as it may appear in logs and errors: without user name and password.</summary>
    public static string Display(Uri url)
    {
        if (string.IsNullOrEmpty(url.UserInfo))
            return url.AbsoluteUri;

        var builder = new UriBuilder(url) { UserName = "", Password = "" };
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>Reads the <c>charset</c> parameter of a raw <c>Content-Type</c> value; quotes are left for the decoder.</summary>
    internal static string? ExtractCharset(string? contentType)
    {
        if (contentType is null)
            return null;

        var match = CharsetRegex().Match(contentType);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, string display, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > MaxResponseBytes)
            throw TooLarge(display);

        var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes)
                    throw TooLarge(display);
                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }

    private static InvalidDataException TooLarge(string display) =>
        new($"The response from {display} is larger than {MaxResponseBytes / (1024 * 1024)} MB.");

    private static string? RawHeader(System.Net.Http.Headers.HttpHeaders headers, string name) =>
        headers.NonValidated.TryGetValues(name, out var values) && values.Count > 0 ? values.ToString() : null;

    [GeneratedRegex(@"\bcharset\s*=\s*(""[^""]*""|'[^']*'|[^\s;,]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CharsetRegex();
}
