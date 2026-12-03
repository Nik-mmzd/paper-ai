using System.Collections;
using System.Globalization;

namespace PaperAi.Plugins;

/// <summary>Kinds of setting fields the core knows how to render.</summary>
public enum SettingKind
{
    /// <summary>Single-line text.</summary>
    Text,
    /// <summary>Multi-line text.</summary>
    Multiline,
    /// <summary>Web address.</summary>
    Url,
    /// <summary>Whole number.</summary>
    Integer,
    /// <summary>On/off switch; values are <c>true</c> and <c>false</c>.</summary>
    Boolean,
    /// <summary>One of <see cref="SettingField.Choices"/>.</summary>
    Choice,
    /// <summary>Secret text such as an API key. The core keeps it in the secret store and never shows it back.</summary>
    Secret,
}

/// <summary>One field of a settings form.</summary>
/// <param name="Key">Key of the value in <see cref="SettingsValues"/>.</param>
/// <param name="Kind">How to render and validate the field.</param>
/// <param name="Label">Field label.</param>
public sealed record SettingField(string Key, SettingKind Kind, LocalizedText Label)
{
    /// <summary>Hint shown under the field.</summary>
    public LocalizedText? Help { get; init; }

    /// <summary>Example value shown in an empty field.</summary>
    public string? Placeholder { get; init; }

    /// <summary>The form cannot be saved while the field is empty.</summary>
    public bool Required { get; init; }

    /// <summary>Value used when the user leaves the field untouched.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>Options for <see cref="SettingKind.Choice"/>.</summary>
    public IReadOnlyList<SettingChoice> Choices { get; init; } = [];
}

/// <summary>An option of a <see cref="SettingKind.Choice"/> field.</summary>
public sealed record SettingChoice(string Value, LocalizedText Label);

/// <summary>Describes a settings form.</summary>
public sealed record SettingsSchema(IReadOnlyList<SettingField> Fields)
{
    /// <summary>A form without fields.</summary>
    public static SettingsSchema Empty { get; } = new([]);
}

/// <summary>Values of a settings form, keyed by <see cref="SettingField.Key"/>.</summary>
public sealed class SettingsValues : IReadOnlyDictionary<string, string?>
{
    private readonly Dictionary<string, string?> _values;

    /// <summary>Creates a value set; keys are compared ordinally.</summary>
    public SettingsValues(IEnumerable<KeyValuePair<string, string?>>? values = null) =>
        _values = new Dictionary<string, string?>(values ?? [], StringComparer.Ordinal);

    /// <summary>No values.</summary>
    public static SettingsValues Empty { get; } = new();

    /// <summary>Returns the value or <c>null</c> when it is missing or blank.</summary>
    public string? Get(string key) =>
        _values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>Returns the value parsed as an integer, or <paramref name="fallback"/>.</summary>
    public int GetInt(string key, int fallback) =>
        int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>Returns the value parsed as a boolean, or <paramref name="fallback"/>.</summary>
    public bool GetBool(string key, bool fallback) =>
        bool.TryParse(Get(key), out var v) ? v : fallback;

    /// <summary>Returns a copy with one value replaced.</summary>
    public SettingsValues With(string key, string? value)
    {
        var copy = new Dictionary<string, string?>(_values, StringComparer.Ordinal) { [key] = value };
        return new SettingsValues(copy);
    }

    /// <inheritdoc />
    public string? this[string key] => _values[key];
    /// <inheritdoc />
    public IEnumerable<string> Keys => _values.Keys;
    /// <inheritdoc />
    public IEnumerable<string?> Values => _values.Values;
    /// <inheritdoc />
    public int Count => _values.Count;
    /// <inheritdoc />
    public bool ContainsKey(string key) => _values.ContainsKey(key);
    /// <inheritdoc />
    public bool TryGetValue(string key, out string? value) => _values.TryGetValue(key, out value);
    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string?>> GetEnumerator() => _values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Keys of source settings that the core reads itself, whatever the plugin.</summary>
public static class CoreSourceSettings
{
    /// <summary>
    /// XPath expressions, one per line, of page parts the core drops before it extracts the article of an item with
    /// <see cref="NewsItem.NeedsFullText"/>, for example reader comments. A plugin whose items need full text may
    /// offer a <see cref="SettingKind.Multiline"/> field with this key; the core checks the expressions when the
    /// source is saved.
    /// </summary>
    public const string FullTextExclude = "fullTextExclude";
}
