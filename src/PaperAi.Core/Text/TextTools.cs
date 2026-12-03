using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PaperAi.Core.Text;

/// <summary>Small text helpers shared by the pipeline.</summary>
public static class TextTools
{
    /// <summary>Cuts text to at most <paramref name="maxChars"/>, preferring a word boundary, and appends an ellipsis.</summary>
    public static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
            return text;
        if (maxChars <= 1)
            return "…";

        var cut = text.LastIndexOfAny([' ', '\n', '\t'], maxChars - 1, Math.Min(200, maxChars - 1));
        if (cut <= 0)
            cut = maxChars - 1;
        return text[..cut].TrimEnd() + "…";
    }

    /// <summary>Lower-case letters and digits separated by single spaces; used for comparing texts.</summary>
    public static string NormalizeForComparison(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var sb = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (pendingSpace && sb.Length > 0)
                    sb.Append(' ');
                pendingSpace = false;
                sb.Append(char.ToLower(ch, CultureInfo.InvariantCulture) == 'ё' ? 'е' : char.ToLowerInvariant(ch));
            }
            else
            {
                pendingSpace = true;
            }
        }

        return sb.ToString();
    }

    /// <summary>Hex SHA-256 of a UTF-8 string.</summary>
    public static string Sha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Collapses spaces and blank lines; keeps single blank lines between paragraphs.</summary>
    public static string NormalizeWhitespace(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => string.Join(' ', l.Split([' ', '\t', ' '], StringSplitOptions.RemoveEmptyEntries)));
        var sb = new StringBuilder();
        var blank = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                blank++;
                continue;
            }

            if (sb.Length > 0)
                sb.Append(blank > 0 ? "\n\n" : "\n");
            blank = 0;
            sb.Append(line);
        }

        return sb.ToString();
    }
}
