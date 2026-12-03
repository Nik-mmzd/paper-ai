using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CodeHollow.FeedReader;
using CodeHollow.FeedReader.Feeds;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss;

/// <summary>A mapped item and whether its time came from the feed (rather than "now").</summary>
internal sealed record MappedItem(NewsItem Item, bool HasDate);

/// <summary>
/// Maps FeedReader items to <see cref="NewsItem"/>. Bodies and identifiers are read from the raw XML
/// where FeedReader would lose information (it HTML-decodes <c>content:encoded</c> a second time and
/// flattens Atom XHTML content to text).
/// </summary>
internal static partial class FeedItemMapper
{
    private static readonly XNamespace ContentNs = "http://purl.org/rss/1.0/modules/content/";
    private static readonly XNamespace DublinCoreNs = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>Maps all items of <paramref name="feed"/> downloaded from <paramref name="feedUrl"/>.</summary>
    public static List<MappedItem> Map(Feed feed, Uri feedUrl, FullTextMode mode, DateTimeOffset now)
    {
        var feedBase = HtmlContent.ResolveHttp(feed.Link, feedUrl) ?? feedUrl;
        var items = new List<MappedItem>(feed.Items?.Count ?? 0);
        if (feed.Items is null)
            return items;

        foreach (var item in feed.Items)
        {
            if (item is not null)
                items.Add(MapItem(item, feedBase, mode, now));
        }

        return items;
    }

    private static MappedItem MapItem(FeedItem item, Uri feedBase, FullTextMode mode, DateTimeOffset now)
    {
        var raw = RawItem.From(item);

        var url = HtmlContent.ResolveHttp(raw.Link, feedBase)
                  ?? (raw.IdIsPermalink ? HtmlContent.ResolveHttp(raw.Id, null) : null);
        var linkBase = url ?? feedBase;

        var summary = HtmlContent.From(raw.Summary, linkBase);
        var content = HtmlContent.From(raw.Content, linkBase);
        var (main, other) = content.Text.Length > summary.Text.Length ? (content, summary) : (summary, content);
        var links = main.Links.Concat(other.Links).Distinct(StringComparer.Ordinal).ToList();

        var title = CleanTitle(raw.Title, raw.TitleIsHtml);
        var published = FeedDates.Parse(raw.Published)
                        ?? FromLibrary(raw.PublishedByLibrary)
                        ?? FeedDates.Parse(raw.Updated)
                        ?? FromLibrary(raw.UpdatedByLibrary);

        var externalId = Clean(raw.Id)
                         ?? url?.AbsoluteUri
                         ?? Clean(raw.Link)
                         ?? Hash(title, raw.Published ?? raw.Updated, main.Text);

        var needsFullText = FullTextHeuristic.NeedsFullText(mode, url?.AbsoluteUri, title, main.Text, main.TextWithoutQuotes);

        var newsItem = new NewsItem(
            externalId,
            published ?? now,
            url?.AbsoluteUri,
            title,
            main.Text,
            links,
            ReplyToExternalId: null,
            ContextOnly: false,
            needsFullText);

        return new MappedItem(newsItem, published is not null);
    }

    /// <summary>Plain one-line title: entities decoded, Atom HTML titles converted to text, whitespace collapsed.</summary>
    internal static string? CleanTitle(string? title, bool isHtml)
    {
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var text = isHtml ? HtmlContent.From(title, null).Text : WebUtility.HtmlDecode(title);
        text = WhitespaceRegex().Replace(text, " ").Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>A date parsed by FeedReader; an unspecified kind is taken as UTC.</summary>
    private static DateTimeOffset? FromLibrary(DateTime? value)
    {
        if (value is not { } date || date == DateTime.MinValue)
            return null;

        return date.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(date),
            DateTimeKind.Local => new DateTimeOffset(date.ToUniversalTime()),
            _ => new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)),
        };
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>Identifier for items without guid and link: stable as long as title, date and text do not change.</summary>
    private static string Hash(string? title, string? date, string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{title}\n{date?.Trim()}\n{text}"));
        return "sha256:" + Convert.ToHexStringLower(bytes, 0, 16);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    /// <summary>The parts of an item the mapper needs, taken from the most faithful place for each feed type.</summary>
    private sealed record RawItem(
        string? Id,
        bool IdIsPermalink,
        string? Link,
        string? Title,
        bool TitleIsHtml,
        string? Summary,
        string? Content,
        string? Published,
        DateTime? PublishedByLibrary,
        string? Updated,
        DateTime? UpdatedByLibrary)
    {
        public static RawItem From(FeedItem item) => item.SpecificItem switch
        {
            AtomFeedItem atom => FromAtom(item, atom),
            JsonFeedItem json => new RawItem(
                json.Id, false, json.Url ?? json.ExternalUrl, json.Title, false,
                json.Summary, json.ContentHtml ?? json.ContentText,
                json.DatePublishedString, json.DatePublished,
                json.DateModifiedString, json.DateModified),
            { Element: { } element } => FromRss(item, element),
            _ => new RawItem(
                item.Id, false, item.Link, item.Title, false,
                item.Description, item.Content,
                item.PublishingDateString, item.PublishingDate, null, null),
        };

        private static RawItem FromRss(FeedItem item, XElement element)
        {
            var ns = element.Name.Namespace;
            var guid = element.Element(ns + "guid");
            var guidIsPermalink = guid is not null
                                  && !string.Equals(guid.Attribute("isPermaLink")?.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
            var id = guid?.Value ?? element.Attribute(RdfNs + "about")?.Value;

            return new RawItem(
                id,
                guid is not null && guidIsPermalink,
                item.Link,
                item.Title,
                false,
                element.Element(ns + "description")?.Value,
                element.Element(ContentNs + "encoded")?.Value,
                element.Element(ns + "pubDate")?.Value ?? element.Element(DublinCoreNs + "date")?.Value,
                item.PublishingDate,
                null,
                null);
        }

        private static RawItem FromAtom(FeedItem item, AtomFeedItem atom)
        {
            var element = atom.Element;
            var titleType = element?.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Attribute("type")?.Value;

            return new RawItem(
                atom.Id,
                false,
                atom.Link,
                item.Title,
                titleType is "html" or "xhtml",
                AtomText(element, "summary"),
                AtomText(element, "content"),
                atom.PublishedDateString,
                atom.PublishedDate,
                atom.UpdatedDateString,
                atom.UpdatedDate);
        }

        /// <summary>Markup of an Atom text construct: XHTML is serialized, HTML and text are taken as they are.</summary>
        private static string? AtomText(XElement? entry, string name)
        {
            var element = entry?.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            if (element is null)
                return null;

            if (string.Equals(element.Attribute("type")?.Value?.Trim(), "xhtml", StringComparison.OrdinalIgnoreCase))
            {
                var container = element.Elements().FirstOrDefault(e => e.Name.LocalName == "div") ?? element;
                return string.Concat(container.Nodes().Select(n => n.ToString(SaveOptions.DisableFormatting)));
            }

            return element.Value;
        }
    }
}
