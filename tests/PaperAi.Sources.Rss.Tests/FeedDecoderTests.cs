using System.Text;

namespace PaperAi.Sources.Rss.Tests;

public class FeedDecoderTests
{
    private const string Russian = "Привет, мир! Съешь же ещё этих мягких французских булок.";

    static FeedDecoderTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static byte[] Xml(string encodingName, string? declared, string body = Russian)
    {
        var declaration = declared is null ? "<?xml version=\"1.0\"?>" : $"<?xml version=\"1.0\" encoding=\"{declared}\"?>";
        return Encoding.GetEncoding(encodingName).GetBytes($"{declaration}<rss><t>{body}</t></rss>");
    }

    private static byte[] NoDeclaration(string encodingName, string body = Russian) =>
        Encoding.GetEncoding(encodingName).GetBytes($"<rss><t>{body}</t></rss>");

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF }, "utf-8")]
    [InlineData(new byte[] { 0xFF, 0xFE }, "utf-16")]
    [InlineData(new byte[] { 0xFE, 0xFF }, "utf-16BE")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }, "utf-32")]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF }, "utf-32BE")]
    public void Byte_order_mark_is_authoritative(byte[] bom, string expected)
    {
        var encoding = Encoding.GetEncoding(expected);
        var bytes = bom.Concat(encoding.GetBytes($"<?xml version=\"1.0\" encoding=\"koi8-r\"?><rss>{Russian}</rss>")).ToArray();

        var (text, detected) = FeedDecoder.Decode(bytes, "windows-1251");

        Assert.Equal(encoding.CodePage, detected.CodePage);
        Assert.StartsWith("<?xml", text);
        Assert.Contains(Russian, text);
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void Utf16_without_byte_order_mark_is_recognized(string name)
    {
        var bytes = Encoding.GetEncoding(name).GetBytes($"<?xml version=\"1.0\" encoding=\"utf-16\"?><rss>{Russian}</rss>");

        var (text, detected) = FeedDecoder.Decode(bytes, null);

        Assert.Equal(Encoding.GetEncoding(name).CodePage, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Http_charset_alone_decides_for_single_byte_text()
    {
        var (text, detected) = FeedDecoder.Decode(NoDeclaration("windows-1251"), "windows-1251");

        Assert.Equal(1251, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Xml_declaration_alone_decides_for_single_byte_text()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("koi8-r", "koi8-r"), null);

        Assert.Equal(20866, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Wrong_utf8_header_loses_to_declaration_when_bytes_are_not_utf8()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("koi8-r", "koi8-r"), "utf-8");

        Assert.Equal(20866, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Valid_utf8_wins_over_wrong_header_when_declaration_says_utf8()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("utf-8", "utf-8"), "windows-1251");

        Assert.Equal(65001, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Valid_utf8_wins_when_labels_disagree()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("utf-8", "windows-1251"), "koi8-r");

        Assert.Equal(65001, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Xml_without_encoding_declaration_counts_as_utf8()
    {
        // A lone wrong header must not turn valid UTF-8 into mojibake: undeclared XML is UTF-8 by the XML spec.
        var (text, detected) = FeedDecoder.Decode(Xml("utf-8", declared: null), "windows-1251");

        Assert.Equal(65001, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Agreeing_labels_are_trusted_even_over_valid_utf8()
    {
        var (_, detected) = FeedDecoder.Decode(Xml("utf-8", "windows-1251"), "windows-1251");

        Assert.Equal(1251, detected.CodePage);
    }

    [Fact]
    public void Without_hints_valid_utf8_is_used()
    {
        var (text, detected) = FeedDecoder.Decode(Encoding.UTF8.GetBytes(Russian), null);

        Assert.Equal(65001, detected.CodePage);
        Assert.Equal(Russian, text);
    }

    [Fact]
    public void Without_hints_invalid_bytes_become_replacement_characters()
    {
        var (text, detected) = FeedDecoder.Decode(Encoding.GetEncoding("windows-1251").GetBytes(Russian), null);

        Assert.Equal(65001, detected.CodePage);
        Assert.Contains('\uFFFD', text);
    }

    [Fact]
    public void Unknown_charset_name_is_ignored()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("windows-1251", "windows-1251"), "x-no-such-charset");

        Assert.Equal(1251, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Theory]
    [InlineData("\"windows-1251\"")]
    [InlineData("'WINDOWS-1251'")]
    [InlineData(" Windows-1251 ")]
    [InlineData("cp1251")]
    [InlineData("win-1251")]
    public void Charset_names_are_normalized(string charset)
    {
        var (text, detected) = FeedDecoder.Decode(NoDeclaration("windows-1251"), charset);

        Assert.Equal(1251, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Utf16_label_on_ascii_compatible_bytes_is_ignored()
    {
        var (text, detected) = FeedDecoder.Decode(Xml("utf-8", "utf-16"), null);

        Assert.Equal(65001, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Html_meta_charset_is_a_document_label()
    {
        var html = "<!DOCTYPE html><html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=windows-1251\"><title>"
                   + Russian + "</title></head></html>";

        var (text, detected) = FeedDecoder.Decode(Encoding.GetEncoding("windows-1251").GetBytes(html), null);

        Assert.Equal(1251, detected.CodePage);
        Assert.Contains(Russian, text);
    }

    [Fact]
    public void Latin1_label_means_windows_1252()
    {
        var bytes = Encoding.GetEncoding(1252).GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss>“quoted” café</rss>");

        var (text, detected) = FeedDecoder.Decode(bytes, null);

        Assert.Equal(1252, detected.CodePage);
        Assert.Contains("“quoted” café", text);
    }

    [Fact]
    public void Leading_byte_order_mark_character_is_stripped()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("<rss/>")).ToArray();

        var (text, _) = FeedDecoder.Decode(bytes, null);

        Assert.Equal("<rss/>", text);
    }

    [Fact]
    public void Empty_input_gives_empty_text()
    {
        var (text, detected) = FeedDecoder.Decode([], "koi8-r");

        Assert.Equal("", text);
        Assert.NotNull(detected);
    }
}
