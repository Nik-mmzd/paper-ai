using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace PaperAi.Sources.Rss;

/// <summary>Plain text and links extracted from an HTML (or plain text) fragment of a feed item.</summary>
/// <param name="Text">Readable text: paragraphs separated by a blank line, line breaks kept, entities decoded.</param>
/// <param name="TextWithoutQuotes">The same text without <c>blockquote</c> content (quoted posts of replies).</param>
/// <param name="Links">Absolute http(s) addresses of all <c>a href</c> links, de-duplicated, in document order.</param>
internal sealed partial record HtmlContent(string Text, string TextWithoutQuotes, IReadOnlyList<string> Links)
{
    public static HtmlContent Empty { get; } = new("", "", []);

    private static readonly HashSet<string> SkippedElements = new(StringComparer.Ordinal)
    {
        "script", "style", "noscript", "template", "head", "title", "img", "picture", "video", "audio",
        "source", "track", "svg", "math", "iframe", "object", "embed", "canvas", "map", "select", "input", "textarea",
    };

    /// <summary>Elements separated from their surroundings by a blank line.</summary>
    private static readonly HashSet<string> ParagraphElements = new(StringComparer.Ordinal)
    {
        "p", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "ul", "ol", "dl", "table", "figure",
        "address", "article", "section", "aside", "header", "footer", "nav", "main", "details", "menu",
    };

    /// <summary>Elements that start and end on their own line.</summary>
    private static readonly HashSet<string> LineElements = new(StringComparer.Ordinal)
    {
        "div", "li", "dt", "dd", "tr", "figcaption", "summary", "caption", "center", "legend", "fieldset", "form",
    };

    /// <summary>
    /// Converts <paramref name="markup"/>. Text without any tags is treated as plain text so that its
    /// line breaks survive; links are then not extracted.
    /// </summary>
    /// <param name="markup">HTML or plain text; <c>null</c> gives <see cref="Empty"/>.</param>
    /// <param name="baseUri">Address that relative links are resolved against.</param>
    public static HtmlContent From(string? markup, Uri? baseUri)
    {
        if (string.IsNullOrWhiteSpace(markup))
            return Empty;

        if (!LooksLikeHtml(markup))
        {
            var plain = FromPlainText(WebUtility.HtmlDecode(markup));
            return new HtmlContent(plain, plain, []);
        }

        var document = new HtmlParser().ParseDocument(markup);
        var walker = new Walker();
        if (document.Body is { } body)
            walker.Walk(body, inPre: false, inQuote: false);

        return new HtmlContent(walker.All.ToString(), walker.WithoutQuotes.ToString(), ExtractLinks(document, baseUri));
    }

    /// <summary>Whether the text contains at least one HTML tag, comment or doctype.</summary>
    public static bool LooksLikeHtml(string text) => TagRegex().IsMatch(text);

    /// <summary>Resolves <paramref name="href"/> against <paramref name="baseUri"/>; returns <c>null</c> unless the result is http or https.</summary>
    public static Uri? ResolveHttp(string? href, Uri? baseUri)
    {
        var value = href?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;

        Uri? result;
        var ok = baseUri is null
            ? Uri.TryCreate(value, UriKind.Absolute, out result)
            : Uri.TryCreate(baseUri, value, out result);

        return ok && result is not null && result.IsAbsoluteUri && (result.Scheme == Uri.UriSchemeHttp || result.Scheme == Uri.UriSchemeHttps)
            ? result
            : null;
    }

    private static List<string> ExtractLinks(IDocument document, Uri? baseUri)
    {
        var links = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            var href = anchor.GetAttribute("href");
            if (href is null || href.TrimStart().StartsWith('#'))
                continue;

            var uri = ResolveHttp(href, baseUri);
            if (uri is not null && seen.Add(uri.AbsoluteUri))
                links.Add(uri.AbsoluteUri);
        }

        return links;
    }

    /// <summary>Normalizes plain text: trims lines and keeps at most one blank line in a row.</summary>
    private static string FromPlainText(string text)
    {
        var builder = new TextBuilder();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        foreach (var line in lines)
        {
            builder.AppendText(line);
            builder.Break(1, append: true);
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"<(?:[A-Za-z][A-Za-z0-9-]*(?:\s[^<>]*)?/?|/[A-Za-z][A-Za-z0-9-]*\s*|!--[\s\S]*?--|!doctype[^<>]*)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagRegex();

    private sealed class Walker
    {
        public TextBuilder All { get; } = new();

        public TextBuilder WithoutQuotes { get; } = new();

        public void Walk(INode node, bool inPre, bool inQuote)
        {
            foreach (var child in node.ChildNodes)
            {
                switch (child)
                {
                    case IText text:
                        AppendText(text.Data, inPre, inQuote);
                        break;

                    case IElement element:
                        WalkElement(element, inPre, inQuote);
                        break;
                }
            }
        }

        private void WalkElement(IElement element, bool inPre, bool inQuote)
        {
            var name = element.LocalName;
            if (SkippedElements.Contains(name))
                return;

            if (name == "br")
            {
                Break(1, append: true, inQuote);
                return;
            }

            if (name == "hr")
            {
                Break(2, append: false, inQuote);
                return;
            }

            var level = ParagraphElements.Contains(name) ? 2 : LineElements.Contains(name) ? 1 : 0;
            Break(level, append: false, inQuote);
            Walk(element, inPre || name == "pre", inQuote || name == "blockquote");
            Break(level, append: false, inQuote);

            if (name is "td" or "th")
            {
                All.Space();
                if (!inQuote)
                    WithoutQuotes.Space();
            }
        }

        private void AppendText(string data, bool inPre, bool inQuote)
        {
            if (inPre)
            {
                var lines = data.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                        Break(1, append: true, inQuote);
                    Append(lines[i], inQuote);
                }

                return;
            }

            Append(data, inQuote);
        }

        private void Append(string text, bool inQuote)
        {
            All.AppendText(text);
            if (!inQuote)
                WithoutQuotes.AppendText(text);
        }

        private void Break(int level, bool append, bool inQuote)
        {
            if (level == 0)
                return;

            All.Break(level, append);
            if (!inQuote)
                WithoutQuotes.Break(level, append);
        }
    }

    /// <summary>
    /// Builds text the way a browser lays it out: whitespace runs collapse into one space, line breaks
    /// are only written between pieces of text, and no more than one blank line appears in a row.
    /// </summary>
    private sealed class TextBuilder
    {
        private readonly StringBuilder _text = new();
        private int _pendingBreaks;
        private bool _pendingSpace;

        public void AppendText(string text)
        {
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    _pendingSpace = true;
                    continue;
                }

                Flush();
                _text.Append(c);
            }
        }

        public void Space() => _pendingSpace = true;

        /// <summary>Requests a line break (1) or a blank line (2); <paramref name="append"/> adds to breaks already requested, as consecutive <c>br</c> do.</summary>
        public void Break(int level, bool append = false) =>
            _pendingBreaks = Math.Min(2, append ? _pendingBreaks + level : Math.Max(_pendingBreaks, level));

        public override string ToString() => _text.ToString();

        private void Flush()
        {
            if (_text.Length > 0)
            {
                if (_pendingBreaks > 0)
                    _text.Append('\n', _pendingBreaks);
                else if (_pendingSpace)
                    _text.Append(' ');
            }

            _pendingBreaks = 0;
            _pendingSpace = false;
        }
    }
}
