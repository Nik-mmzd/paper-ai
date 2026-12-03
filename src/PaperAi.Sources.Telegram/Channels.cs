using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram;

/// <summary>How the user named a channel: <c>@name</c>, <c>name</c>, a t.me link or a numeric id.</summary>
internal readonly partial record struct ChannelReference(string? Username, long? Id)
{
    /// <summary>Reads a reference; <c>null</c> when it is none of the accepted forms.</summary>
    public static ChannelReference? Parse(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;

        // Numeric ids, also in the Bot API form -100xxxxxxxxxx.
        if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            var id = Math.Abs(number);
            if (value.StartsWith("-100", StringComparison.Ordinal) && id > 1_000_000_000_000)
                id -= 1_000_000_000_000;
            return id > 0 ? new ChannelReference(null, id) : null;
        }

        var link = LinkPattern().Match(value);
        if (link.Success)
        {
            if (link.Groups["private"].Success)
                return new ChannelReference(null, long.Parse(link.Groups["private"].Value, CultureInfo.InvariantCulture));
            value = link.Groups["name"].Value;
        }

        value = value.TrimStart('@');
        return UsernamePattern().IsMatch(value) ? new ChannelReference(value, null) : null;
    }

    /// <summary>The value stored in the source settings for a found channel.</summary>
    public static string Format(TgChannel channel) =>
        channel.Username is { Length: > 0 } name ? "@" + name : channel.Id.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?(?:t|telegram)\.(?:me|dog)/(?:s/)?(?:c/(?<private>\d+)|(?<name>[A-Za-z0-9_]+))(?:/\d+)?/?(?:\?.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{3,31}$")]
    private static partial Regex UsernamePattern();
}

/// <summary>The cursor stored by the core: the id of the newest message seen.</summary>
internal static class TelegramCursor
{
    private sealed record State(int V, long ChannelId, int Last);

    /// <summary>The last message id for this channel, or 0 (also when the source now points to another channel).</summary>
    public static int Read(string? cursor, long channelId)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            return 0;
        try
        {
            var state = JsonSerializer.Deserialize<State>(cursor, JsonOptions);
            return state is { V: 1 } && state.ChannelId == channelId ? Math.Max(0, state.Last) : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    public static string Write(long channelId, int last) => JsonSerializer.Serialize(new State(1, channelId, last), JsonOptions);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

/// <summary>Turns channel messages into news items.</summary>
internal static class Posts
{
    /// <summary>
    /// Builds news items: service messages and posts without text are skipped, an album becomes one item (its first
    /// message, the caption and the links of all its parts).
    /// </summary>
    public static List<NewsItem> Build(TgChannel channel, IEnumerable<TgMessage> messages, bool contextOnly = false)
    {
        var items = new List<NewsItem>();
        foreach (var group in messages.Where(m => !m.IsService).GroupBy(m => m.GroupedId ?? -m.Id).Select(g => g.OrderBy(m => m.Id).ToList()))
        {
            var first = group[0];
            var text = group.Select(m => m.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim();
            if (string.IsNullOrEmpty(text))
                continue;
            var links = group.SelectMany(m => m.Links).Distinct(StringComparer.Ordinal).ToList();
            var reply = group.Select(m => m.ReplyToId).FirstOrDefault(r => r is not null);
            items.Add(new NewsItem(
                first.Id.ToString(CultureInfo.InvariantCulture), first.Date, MessageUrl(channel, first.Id), null, text, links,
                reply?.ToString(CultureInfo.InvariantCulture), contextOnly, NeedsFullText: false));
        }

        return items;
    }

    /// <summary>Link to a post: <c>t.me/name/id</c> for public channels, <c>t.me/c/id/id</c> for private ones.</summary>
    public static string MessageUrl(TgChannel channel, int messageId) => channel.Username is { Length: > 0 } name
        ? $"https://t.me/{name}/{messageId.ToString(CultureInfo.InvariantCulture)}"
        : $"https://t.me/c/{channel.Id.ToString(CultureInfo.InvariantCulture)}/{messageId.ToString(CultureInfo.InvariantCulture)}";
}
