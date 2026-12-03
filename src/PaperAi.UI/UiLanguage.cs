using System.Globalization;
using PaperAi.Core.Settings;

namespace PaperAi.UI;

/// <summary>
/// The interface language from settings, followed when settings change. Components take texts and formats from
/// here rather than from the ambient culture: in a WPF host the dispatcher keeps its own thread culture, so a
/// culture set from an event handler does not reach later renders.
/// </summary>
public sealed class UiLanguage
{
    private readonly ISettingsStore? _settings;
    private volatile Cultures _current;

    /// <summary>Reads the language from settings and follows its changes.</summary>
    public UiLanguage(ISettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _current = Read();
        settings.Changed += (_, _) => _current = Read();
    }

    private UiLanguage(string? language)
    {
        var (ui, format) = UiCulture.Resolve(language);
        _current = new Cultures(ui, format);
    }

    /// <summary>A language that does not follow settings: a two-letter code, or the system language when empty.</summary>
    public static UiLanguage Fixed(string? language) => new(language);

    /// <summary>Culture of interface texts.</summary>
    public CultureInfo Culture => _current.Ui;

    /// <summary>Culture of dates and numbers.</summary>
    public CultureInfo FormatCulture => _current.Format;

    private Cultures Read()
    {
        var (ui, format) = UiCulture.Resolve(_settings!.Get().General.UiLanguage);
        return new Cultures(ui, format);
    }

    private sealed record Cultures(CultureInfo Ui, CultureInfo Format);
}
