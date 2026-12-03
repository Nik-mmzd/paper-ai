using System.Text;
using System.Text.RegularExpressions;

namespace PaperAi.Core.Output;

/// <summary>
/// Counts pages of a PDF made by the print engine, which writes page objects as plain dictionaries
/// (no compressed object streams). Enough to enforce the print limit; not a general PDF parser.
/// </summary>
public static partial class PdfPageCounter
{
    /// <summary>Number of pages, or 0 when none were found.</summary>
    public static int Count(ReadOnlySpan<byte> pdf)
    {
        // Latin-1 maps every byte to one char, so binary streams cannot break the text search.
        var text = Encoding.Latin1.GetString(pdf);
        var pages = PageObject().Count(text);
        if (pages > 0)
            return pages;

        // Fallback: the largest /Count of a page tree node.
        var max = 0;
        foreach (Match m in TreeCount().Matches(text))
        {
            var group = m.Groups[1].Success ? m.Groups[1] : m.Groups[2];
            if (int.TryParse(group.ValueSpan, out var n) && n > max)
                max = n;
        }

        return max;
    }

    // "/Type /Page" not followed by "s" (that would be the page tree, /Pages).
    [GeneratedRegex(@"/Type\s*/Page(?![A-Za-z])")]
    private static partial Regex PageObject();

    [GeneratedRegex(@"/Type\s*/Pages\b[^>]*?/Count\s+(\d+)|/Count\s+(\d+)[^>]*?/Type\s*/Pages\b")]
    private static partial Regex TreeCount();
}
