using System.Globalization;

namespace PaperAi.UI;

/// <summary>Interface language switching.</summary>
public static class UiCulture
{
    // Captured before the first change so that "system language" can be restored later; see CaptureSystemCulture.
    private static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;
    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentCulture;

    /// <summary>Languages the interface is translated to, as two-letter codes.</summary>
    public static IReadOnlyList<string> Supported { get; } = ["en", "ru"];

    /// <summary>
    /// Applies the interface language from settings: a two-letter code, or the system language when empty or
    /// unknown. Sets the default culture for new threads and the culture of the calling context; text and
    /// date formatting follow the interface language.
    /// </summary>
    /// <remarks>Call it once at startup before the window opens, and after the language setting changes.</remarks>
    public static void Apply(string? language)
    {
        var (uiCulture, culture) = Resolve(language);
        CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentUICulture = uiCulture;
        CultureInfo.CurrentCulture = culture;
    }

    /// <summary>
    /// Remembers the system language before anything changes the culture. Called from <c>AddPaperAiUi</c>, which
    /// the host runs before applying the language from settings.
    /// </summary>
    internal static void CaptureSystemCulture() => _ = (SystemUiCulture, SystemCulture);

    /// <summary>The cultures <see cref="Apply"/> would set for <paramref name="language"/>.</summary>
    internal static (CultureInfo UiCulture, CultureInfo Culture) Resolve(string? language)
    {
        var code = language?.Trim();
        if (string.IsNullOrEmpty(code) || !Supported.Contains(code, StringComparer.OrdinalIgnoreCase))
            return (SystemUiCulture, SystemCulture);

        // Keep the regional formats of the system when its language is the chosen one (en-GB stays en-GB).
        code = code.ToLowerInvariant();
        var culture = SystemCulture.TwoLetterISOLanguageName == code ? SystemCulture : CultureInfo.GetCultureInfo(code);
        var uiCulture = SystemUiCulture.TwoLetterISOLanguageName == code ? SystemUiCulture : CultureInfo.GetCultureInfo(code);
        return (uiCulture, culture);
    }
}
