using System.Text;
using System.Text.RegularExpressions;
using Utf8 = System.Text.Unicode.Utf8;

namespace PaperAi.Sources.Rss;

/// <summary>
/// Turns downloaded feed bytes into text. Feeds and servers mislabel encodings often enough that
/// neither the HTTP header nor the XML declaration can be trusted alone, so both are weighed
/// against what the bytes actually look like.
/// </summary>
/// <remarks>
/// Order of evidence:
/// <list type="number">
/// <item>A byte order mark is authoritative; so is the byte pattern of UTF-16/UTF-32 text without one.</item>
/// <item>Labels: the HTTP <c>charset</c> first, then the document's own label — the <c>encoding</c> of the
/// XML declaration or an HTML <c>meta</c> charset. An XML or JSON document without a label is UTF-8 by its
/// specification, so it counts as labelled UTF-8. Unknown names are ignored.</item>
/// <item>Valid UTF-8 wins when there are no labels or one of them says UTF-8, and also when the labels
/// disagree with each other while the bytes are valid non-ASCII UTF-8 (a mislabelled feed).</item>
/// <item>Otherwise the first label that is not UTF-8 wins (HTTP over the document, as in RFC 7303).</item>
/// <item>If nothing fits, the bytes are decoded as UTF-8 with replacement characters.</item>
/// </list>
/// </remarks>
internal static partial class FeedDecoder
{
    /// <summary>How many leading bytes are scanned for an in-document label.</summary>
    private const int PrefixLength = 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    static FeedDecoder() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Decodes <paramref name="bytes"/>; <paramref name="httpCharset"/> is the raw <c>charset</c> parameter, if any.</summary>
    public static (string Text, Encoding Encoding) Decode(byte[] bytes, string? httpCharset)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var (bomEncoding, bomLength) = DetectBom(bytes);
        if (bomEncoding is not null)
            return (StripBom(bomEncoding.GetString(bytes, bomLength, bytes.Length - bomLength)), bomEncoding);

        var unmarked = DetectUnmarkedUtf16Or32(bytes);
        if (unmarked is not null)
            return (StripBom(unmarked.GetString(bytes)), unmarked);

        var candidates = new List<Encoding>(2);
        AddCandidate(candidates, Resolve(httpCharset));
        AddCandidate(candidates, ReadDocumentLabel(bytes));

        var validUtf8 = Utf8.IsValid(bytes);
        if (validUtf8)
        {
            if (candidates.Count == 0 || candidates.Exists(IsUtf8))
                return (StripBom(Utf8NoBom.GetString(bytes)), Utf8NoBom);

            if (candidates.Count > 1 && !Ascii.IsValid(bytes))
                return (StripBom(Utf8NoBom.GetString(bytes)), Utf8NoBom);
        }

        // A UTF-8 label on bytes that are not valid UTF-8 is wrong, so it does not count here.
        var chosen = candidates.Find(e => !IsUtf8(e)) ?? Utf8NoBom;
        return (StripBom(chosen.GetString(bytes)), chosen);
    }

    /// <summary>
    /// Maps a charset name to an encoding, or <c>null</c> when the name is unknown or cannot describe
    /// bytes that have no byte order mark (UTF-16, UTF-32, UTF-7).
    /// </summary>
    internal static Encoding? Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var normalized = name.Trim().Trim('"', '\'').Trim().ToLowerInvariant();
        if (normalized.Length == 0)
            return null;

        normalized = WindowsAliasRegex().Replace(normalized, "windows-$1");
        normalized = normalized switch
        {
            "utf8" => "utf-8",
            "koi8r" => "koi8-r",
            "koi8u" => "koi8-u",
            _ => normalized,
        };

        Encoding encoding;
        try
        {
            encoding = Encoding.GetEncoding(normalized);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }

        return encoding.CodePage switch
        {
            1200 or 1201 or 12000 or 12001 or 65000 => null,
            // As in browsers: Latin-1 and ASCII labels mean windows-1252 in practice.
            28591 or 20127 => Encoding.GetEncoding(1252),
            65001 => Utf8NoBom,
            _ => encoding,
        };
    }

    private static void AddCandidate(List<Encoding> candidates, Encoding? encoding)
    {
        if (encoding is not null && !candidates.Exists(e => e.CodePage == encoding.CodePage))
            candidates.Add(encoding);
    }

    private static bool IsUtf8(Encoding encoding) => encoding.CodePage == 65001;

    private static (Encoding? Encoding, int Length) DetectBom(byte[] b)
    {
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xFE && b[2] == 0 && b[3] == 0)
            return (new UTF32Encoding(bigEndian: false, byteOrderMark: false), 4);
        if (b.Length >= 4 && b[0] == 0 && b[1] == 0 && b[2] == 0xFE && b[3] == 0xFF)
            return (new UTF32Encoding(bigEndian: true, byteOrderMark: false), 4);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
            return (Utf8NoBom, 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
            return (new UnicodeEncoding(bigEndian: false, byteOrderMark: false), 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
            return (new UnicodeEncoding(bigEndian: true, byteOrderMark: false), 2);
        return (null, 0);
    }

    /// <summary>Recognizes an ASCII character such as <c>&lt;</c> or <c>{</c> written in UTF-16 or UTF-32 without a byte order mark.</summary>
    private static Encoding? DetectUnmarkedUtf16Or32(byte[] b)
    {
        if (b.Length < 4)
            return null;
        if (b[0] != 0 && b[1] == 0 && b[2] == 0 && b[3] == 0)
            return new UTF32Encoding(bigEndian: false, byteOrderMark: false);
        if (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] != 0)
            return new UTF32Encoding(bigEndian: true, byteOrderMark: false);
        if (b[0] != 0 && b[1] == 0 && b[2] != 0 && b[3] == 0)
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
        if (b[0] == 0 && b[1] != 0 && b[2] == 0 && b[3] != 0)
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
        return null;
    }

    /// <summary>
    /// Reads the document's own encoding label from its first bytes. XML without an <c>encoding</c>
    /// attribute and JSON are UTF-8 by definition; HTML without a meta charset has no label.
    /// </summary>
    private static Encoding? ReadDocumentLabel(byte[] bytes)
    {
        var prefix = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, PrefixLength)).TrimStart();

        var declaration = XmlDeclarationRegex().Match(prefix);
        if (declaration.Success)
        {
            var encoding = EncodingAttributeRegex().Match(declaration.Value);
            return encoding.Success ? Resolve(encoding.Groups[1].Value) : Utf8NoBom;
        }

        if (prefix.StartsWith('{') || prefix.StartsWith('['))
            return Utf8NoBom;

        if (HtmlStartRegex().IsMatch(prefix))
        {
            var meta = MetaCharsetRegex().Match(prefix);
            return meta.Success ? Resolve(meta.Groups[1].Value) : null;
        }

        return prefix.StartsWith('<') ? Utf8NoBom : null;
    }

    private static string StripBom(string text) => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    [GeneratedRegex(@"^<\?xml\b[^>]*\?>", RegexOptions.CultureInvariant)]
    private static partial Regex XmlDeclarationRegex();

    [GeneratedRegex(@"\bencoding\s*=\s*[""']([^""']*)[""']", RegexOptions.CultureInvariant)]
    private static partial Regex EncodingAttributeRegex();

    [GeneratedRegex(@"^(?:<!--.*?-->\s*)*<(?:!doctype\s+html|html|head|meta|body)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlStartRegex();

    [GeneratedRegex(@"<meta\b[^>]*?\bcharset\s*=\s*[""']?\s*([A-Za-z0-9._:\-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetaCharsetRegex();

    [GeneratedRegex(@"^(?:x-)?(?:cp|win|windows)-?(125[0-8])$", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsAliasRegex();
}
