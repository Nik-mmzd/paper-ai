using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PaperAi.Sources.Rss;

/// <summary>
/// What the plugin remembers about a feed between fetches: the newest item time and the HTTP
/// validators for a conditional GET. Serialized as compact JSON; the core treats it as opaque.
/// </summary>
/// <param name="Url">Feed address the cursor belongs to; a cursor of another address is ignored.</param>
/// <param name="Newest">Publication time of the newest item seen so far.</param>
/// <param name="ETag">Raw <c>ETag</c> of the last response.</param>
/// <param name="LastModified">Raw <c>Last-Modified</c> of the last response.</param>
internal sealed record FeedCursor(string? Url, DateTimeOffset? Newest, string? ETag, string? LastModified)
{
    private const int Version = 1;

    public static FeedCursor Empty { get; } = new(null, null, null, null);

    /// <summary>Reads a cursor; <c>null</c>, garbage, an unknown version or another feed address give <see cref="Empty"/>.</summary>
    public static FeedCursor Parse(string? json, string url)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Empty;

        try
        {
            if (JsonNode.Parse(json) is not JsonObject root
                || root["v"] is not JsonValue version || !version.TryGetValue(out int v) || v != Version)
                return Empty;

            var cursorUrl = GetString(root, "url");
            if (!string.Equals(cursorUrl, url, StringComparison.Ordinal))
                return Empty;

            DateTimeOffset? newest = null;
            if (GetString(root, "newest") is { } text
                && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                newest = parsed.ToUniversalTime();

            return new FeedCursor(cursorUrl, newest, GetString(root, "etag"), GetString(root, "lastModified"));
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            // Duplicate keys surface as ArgumentException; wrong value kinds as InvalidOperationException.
            return Empty;
        }
    }

    public string Serialize()
    {
        var root = new JsonObject { ["v"] = Version, ["url"] = Url };
        if (Newest is { } newest)
            root["newest"] = newest.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(ETag))
            root["etag"] = ETag;
        if (!string.IsNullOrEmpty(LastModified))
            root["lastModified"] = LastModified;
        return root.ToJsonString();
    }

    private static string? GetString(JsonObject root, string name) =>
        root[name] is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
