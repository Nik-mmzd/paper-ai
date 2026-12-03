using System.Text;
using System.Text.RegularExpressions;

namespace PaperAi.Sources.Rss;

/// <summary>Value of the <c>fullText</c> source setting.</summary>
internal enum FullTextMode
{
    /// <summary>Decide per item with <see cref="FullTextHeuristic"/>.</summary>
    Auto,
    /// <summary>Always ask the core to download the article.</summary>
    Always,
    /// <summary>Never ask; the feed text is all there is.</summary>
    Never,
}

/// <summary>Decides whether a feed item is only a preview of an article that the core should download.</summary>
internal static partial class FullTextHeuristic
{
    /// <summary>Texts at least this long are treated as complete.</summary>
    public const int CompleteTextLength = 2500;

    public static FullTextMode ParseMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "always" => FullTextMode.Always,
        "never" => FullTextMode.Never,
        _ => FullTextMode.Auto,
    };

    /// <summary>
    /// In <see cref="FullTextMode.Auto"/>: a long text is complete; a text ending with a truncation
    /// marker is a preview; a post whose title is just the beginning of its text (Telegram converters,
    /// microblogs) or that has no title is complete; a distinct headline over a short text is a preview.
    /// </summary>
    /// <param name="mode">Source setting.</param>
    /// <param name="url">Item address; without one there is nothing to download.</param>
    /// <param name="title">Item title.</param>
    /// <param name="text">Plain text of the item.</param>
    /// <param name="textWithoutQuotes">The text without quoted posts; a reply starts with the quote, its title with the reply.</param>
    public static bool NeedsFullText(FullTextMode mode, string? url, string? title, string text, string? textWithoutQuotes = null)
    {
        if (url is null)
            return false;

        switch (mode)
        {
            case FullTextMode.Always:
                return true;
            case FullTextMode.Never:
                return false;
        }

        if (text.Length >= CompleteTextLength)
            return false;

        if (EndsWithTruncationMarker(text))
            return true;

        var normalizedTitle = Normalize(title);
        if (normalizedTitle.Length == 0)
            return false;

        if (Normalize(text).StartsWith(normalizedTitle, StringComparison.Ordinal))
            return false;

        if (textWithoutQuotes is not null && textWithoutQuotes.Length != text.Length
            && Normalize(textWithoutQuotes).StartsWith(normalizedTitle, StringComparison.Ordinal))
            return false;

        return true;
    }

    /// <summary>Whether the text ends with "…", "[...]", "Read more" and the like, possibly followed by punctuation.</summary>
    public static bool EndsWithTruncationMarker(string text) => TruncationRegex().IsMatch(text);

    /// <summary>Lower-case letters and digits only, every other run of characters (spaces, punctuation, emoji) collapsed into one space.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var builder = new StringBuilder(text.Length);
        var separator = false;
        foreach (var rune in text.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(rune))
            {
                separator = true;
                continue;
            }

            if (separator && builder.Length > 0)
                builder.Append(' ');
            separator = false;
            builder.Append(Rune.ToLowerInvariant(rune).ToString());
        }

        return builder.ToString();
    }

    [GeneratedRegex(
        @"(?:…|\.\.\.|\[…\]|\[\.\.\.\]|\bread\s+more|\bcontinue\s+reading|\bчитать\s+далее|\bподробнее)[\p{P}\p{S}\s]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TruncationRegex();
}
