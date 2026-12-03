using System.Globalization;

namespace PaperAi.Plugins;

/// <summary>
/// User-facing text with optional translations keyed by two-letter language code (<c>ru</c>, <c>en</c>).
/// </summary>
public sealed record LocalizedText(string Default, IReadOnlyDictionary<string, string>? Translations = null)
{
    /// <summary>Returns the translation for the culture or its parents, falling back to <see cref="Default"/>.</summary>
    public string Get(CultureInfo culture)
    {
        if (Translations is not null)
        {
            for (var c = culture; !Equals(c, CultureInfo.InvariantCulture); c = c.Parent)
            {
                if (Translations.TryGetValue(c.Name, out var text))
                    return text;
            }
        }

        return Default;
    }

    /// <summary>Returns the text for <see cref="CultureInfo.CurrentUICulture"/>.</summary>
    public override string ToString() => Get(CultureInfo.CurrentUICulture);

    /// <summary>Creates a text with an English default and a Russian translation.</summary>
    public static LocalizedText EnRu(string en, string ru) =>
        new(en, new Dictionary<string, string> { ["en"] = en, ["ru"] = ru });

    /// <summary>Creates a text without translations.</summary>
    public static implicit operator LocalizedText(string text) => new(text);
}
