using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using CodeHollow.FeedReader;

namespace PaperAi.Sources.Rss;

/// <summary>Parses decoded feed text with FeedReader, repairing the most common XML damage once if needed.</summary>
internal static partial class FeedTextParser
{
    private static readonly HashSet<string> XmlEntities = new(StringComparer.Ordinal) { "amp", "lt", "gt", "quot", "apos" };

    /// <summary>Parses RSS 0.9x/1.0/2.0, Atom or JSON Feed.</summary>
    /// <exception cref="InvalidDataException">The text is not a feed.</exception>
    public static Feed Parse(string text, string displayUrl)
    {
        try
        {
            return FeedReader.ReadFromString(text);
        }
        catch (XmlException first)
        {
            var repaired = RepairEntities(text);
            if (string.Equals(repaired, text, StringComparison.Ordinal))
                throw NotAFeed(displayUrl, first);

            try
            {
                return FeedReader.ReadFromString(repaired);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw NotAFeed(displayUrl, e);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw NotAFeed(displayUrl, e);
        }
    }

    /// <summary>Like <see cref="Parse"/> but returns <c>false</c> instead of throwing.</summary>
    public static bool TryParse(string text, out Feed? feed)
    {
        try
        {
            feed = Parse(text, "");
            return true;
        }
        catch (InvalidDataException)
        {
            feed = null;
            return false;
        }
    }

    /// <summary>
    /// Replaces HTML named entities that XML does not know (<c>&amp;nbsp;</c>, <c>&amp;mdash;</c>) with
    /// numeric references and escapes bare ampersands. Both are frequent in hand-made feeds.
    /// </summary>
    internal static string RepairEntities(string xml) => AmpersandRegex().Replace(xml, static m =>
    {
        if (!m.Groups["entity"].Success)
            return "&amp;";

        var name = m.Groups["entity"].Value;
        if (name.StartsWith('#') || XmlEntities.Contains(name))
            return m.Value;

        var decoded = WebUtility.HtmlDecode(m.Value);
        if (string.Equals(decoded, m.Value, StringComparison.Ordinal))
            return "&amp;" + name + ";";

        var builder = new StringBuilder();
        foreach (var rune in decoded.EnumerateRunes())
            builder.Append("&#").Append(rune.Value.ToString(CultureInfo.InvariantCulture)).Append(';');
        return builder.ToString();
    });

    private static InvalidDataException NotAFeed(string displayUrl, Exception inner) =>
        new($"The response from {displayUrl} is not an RSS, Atom or JSON feed: {inner.Message}", inner);

    [GeneratedRegex(@"&(?:(?<entity>#[0-9]{1,7}|#[xX][0-9A-Fa-f]{1,6}|[A-Za-z][A-Za-z0-9]{0,31});)?", RegexOptions.CultureInvariant)]
    private static partial Regex AmpersandRegex();
}
