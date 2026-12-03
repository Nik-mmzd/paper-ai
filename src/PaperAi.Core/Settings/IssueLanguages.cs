using System.Globalization;

namespace PaperAi.Core.Settings;

/// <summary>
/// The issue language is free: any language the model can write in. It is stored as a language code when one
/// can be recognized ("uk", also from "Українська" or "Ukrainian"), otherwise as typed.
/// </summary>
public static class IssueLanguages
{
    /// <summary>Codes offered as suggestions; any other code or language name is accepted too.</summary>
    public static IReadOnlyList<string> Suggested { get; } = ["ru", "uk", "en", "be", "kk", "pl", "de", "fr", "es", "it"];

    /// <summary>Recognizes a language code or a language name (native, English or in the interface language).</summary>
    public static string Normalize(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0)
            return "en";
        if (string.Equals(text, "ua", StringComparison.OrdinalIgnoreCase))
            return "uk"; // A common mistake: "ua" is the country, "uk" the language.

        if (TryGetCulture(text) is { } culture)
            return culture.Name;

        foreach (var c in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (c.Name.Length == 0)
                continue;
            if (string.Equals(c.NativeName, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.EnglishName, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.DisplayName, text, StringComparison.OrdinalIgnoreCase))
                return c.Name;
        }

        return text;
    }

    /// <summary>Native name with a capital letter ("Українська"), or the value itself when it is not a known code.</summary>
    public static string DisplayName(string language)
    {
        if (TryGetCulture(language) is not { } culture)
            return language;
        var name = culture.NativeName;
        return name.Length == 0 ? language : culture.TextInfo.ToUpper(name[0]) + name[1..];
    }

    /// <summary>Whether the value is a recognized language code.</summary>
    public static bool IsKnown(string language) => TryGetCulture(language) is not null;

    private static CultureInfo? TryGetCulture(string value)
    {
        if (value.Length is < 2 or > 16 || !value.All(ch => char.IsAsciiLetter(ch) || ch == '-'))
            return null;
        try
        {
            var culture = CultureInfo.GetCultureInfo(value, predefinedOnly: true);
            return culture.Name.Length == 0 ? null : culture;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}
