using System.Text;
using System.Text.RegularExpressions;

namespace PaperAi.Core.Text;

/// <summary>
/// Inserts soft hyphens (U+00AD) so that justified narrow columns do not get wide gaps.
/// Chromium (and so WebView2) has no Russian or Ukrainian hyphenation dictionary, so these languages are
/// hyphenated here with P. Khristenko's rules: letter classes (vowel, consonant, й/ъ/ь) decide where a word
/// may break. Other languages are left to CSS <c>hyphens: auto</c>.
/// </summary>
public static partial class SoftHyphenator
{
    /// <summary>The soft hyphen character.</summary>
    public const char SoftHyphen = '­';

    private sealed record Alphabet(Regex Word, Regex[] Rules);

    private static readonly Alphabet Russian = Build("аеёиоуыэюя", "бвгджзклмнпрстфхцчшщ", "йъь", "а-яё", "[а-яёА-ЯЁ]{5,}");

    // Ukrainian: є, і, ї are vowels, ґ a consonant. Words with an apostrophe (м'ясо) are split at it by the
    // word pattern and so never break next to it.
    private static readonly Alphabet Ukrainian = Build("аеєиіїоуюя", "бвгґджзклмнпрстфхцчшщ", "йь", "а-щьюяєіїґ", "[а-щьюяєіїґА-ЩЬЮЯЄІЇҐ]{5,}");

    /// <summary>Hyphenates the text for the issue language; languages other than Russian and Ukrainian are returned unchanged.</summary>
    public static string Hyphenate(string text, string language)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        var alphabet = language.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? Russian
            : language.StartsWith("uk", StringComparison.OrdinalIgnoreCase) ? Ukrainian
            : null;
        return alphabet is null ? text : alphabet.Word.Replace(text, m => HyphenateWord(m.Value, alphabet));
    }

    /// <summary>Hyphenates one Russian word; abbreviations and short words stay whole.</summary>
    public static string HyphenateRussianWord(string word) => HyphenateWord(word, Russian);

    /// <summary>Hyphenates one Ukrainian word; abbreviations and short words stay whole.</summary>
    public static string HyphenateUkrainianWord(string word) => HyphenateWord(word, Ukrainian);

    private static string HyphenateWord(string word, Alphabet alphabet)
    {
        if (word.Length < 5 || word.Count(char.IsUpper) > 1)
            return word;

        var lower = word.ToLowerInvariant();
        var breaks = new SortedSet<int>();
        foreach (var rule in alphabet.Rules)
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

    /// <summary>Khristenko's six rules as zero-width patterns: a match position is an allowed break.</summary>
    private static Alphabet Build(string vowels, string consonants, string signs, string letterRange, string word)
    {
        var v = $"[{vowels}]";
        var c = $"[{consonants}]";
        var x = $"[{signs}]";
        var l = $"[{letterRange}]";
        Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant);
        return new Alphabet(R(word),
        [
            R($"(?<={x})(?={l}{l})"),
            R($"(?<={v})(?={v}{l})"),
            R($"(?<={v}{c})(?={c}{v})"),
            R($"(?<={c}{v})(?={c}{v})"),
            R($"(?<={v}{c})(?={c}{c}{v})"),
            R($"(?<={v}{c}{c})(?={c}{c}{v})"),
        ]);
    }
}
