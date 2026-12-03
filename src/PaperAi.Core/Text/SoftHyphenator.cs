using System.Text;
using System.Text.RegularExpressions;

namespace PaperAi.Core.Text;

/// <summary>
/// Inserts soft hyphens (U+00AD) so that justified narrow columns do not get wide gaps.
/// Chromium (and so WebView2) has no Russian hyphenation dictionary, so Russian is hyphenated here with
/// P. Khristenko's rules: letter classes (vowel, consonant, й/ъ/ь) decide where a word may break.
/// Other languages are left to CSS <c>hyphens: auto</c>.
/// </summary>
public static partial class SoftHyphenator
{
    /// <summary>The soft hyphen character.</summary>
    public const char SoftHyphen = '­';

    private const string V = "[аеёиоуыэюя]";
    private const string C = "[бвгджзклмнпрстфхцчшщ]";
    private const string X = "[йъь]";
    private const string L = "[а-яё]";

    // Zero-width rules: a match position is an allowed break.
    private static readonly Regex[] Rules =
    [
        new($"(?<={X})(?={L}{L})", RegexOptions.CultureInvariant),
        new($"(?<={V})(?={V}{L})", RegexOptions.CultureInvariant),
        new($"(?<={V}{C})(?={C}{V})", RegexOptions.CultureInvariant),
        new($"(?<={C}{V})(?={C}{V})", RegexOptions.CultureInvariant),
        new($"(?<={V}{C})(?={C}{C}{V})", RegexOptions.CultureInvariant),
        new($"(?<={V}{C}{C})(?={C}{C}{V})", RegexOptions.CultureInvariant),
    ];

    /// <summary>Hyphenates the text for the issue language; languages other than Russian are returned unchanged.</summary>
    public static string Hyphenate(string text, string language)
    {
        if (string.IsNullOrEmpty(text) || !language.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
            return text;
        return CyrillicWord().Replace(text, m => HyphenateRussianWord(m.Value));
    }

    /// <summary>Hyphenates one Russian word; abbreviations and short words stay whole.</summary>
    public static string HyphenateRussianWord(string word)
    {
        if (word.Length < 5 || word.Count(char.IsUpper) > 1)
            return word;

        var lower = word.ToLowerInvariant();
        var breaks = new SortedSet<int>();
        foreach (var rule in Rules)
        {
            foreach (Match m in rule.Matches(lower))
            {
                // Never leave a single letter on either line.
                if (m.Index >= 2 && word.Length - m.Index >= 2)
                    breaks.Add(m.Index);
            }
        }

        if (breaks.Count == 0)
            return word;

        var sb = new StringBuilder(word.Length + breaks.Count);
        var last = 0;
        foreach (var position in breaks)
        {
            sb.Append(word, last, position - last).Append(SoftHyphen);
            last = position;
        }

        return sb.Append(word, last, word.Length - last).ToString();
    }

    [GeneratedRegex("[а-яёА-ЯЁ]{5,}", RegexOptions.CultureInvariant)]
    private static partial Regex CyrillicWord();
}
