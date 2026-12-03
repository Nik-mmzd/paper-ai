using Microsoft.Extensions.Localization;

namespace PaperAi.UI.Resources;

/// <summary>
/// Marker for the interface strings in <c>Strings.resx</c> (English) and <c>Strings.ru.resx</c> (Russian);
/// components use <c>IStringLocalizer&lt;Strings&gt;</c>.
/// </summary>
public sealed class Strings
{
    private Strings()
    {
    }
}

/// <summary>Interface strings outside the interface.</summary>
public static class UiText
{
    /// <summary>
    /// Strings in a fixed language: a two-letter code, or the system language when empty. For hosts that print
    /// messages before their services exist.
    /// </summary>
    public static IStringLocalizer<Strings> ForLanguage(string? language) => new UiStringLocalizer(UiLanguage.Fixed(language));
}
