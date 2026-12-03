using System.Globalization;
using PaperAi.Plugins;

namespace PaperAi.UI.Forms;

/// <summary>Why a field value is not accepted.</summary>
public enum FieldError
{
    /// <summary>The field must not be empty.</summary>
    Required,

    /// <summary>Not a web address.</summary>
    InvalidUrl,

    /// <summary>Not a whole number.</summary>
    InvalidInteger,

    /// <summary>Not one of the offered options.</summary>
    InvalidChoice,

    /// <summary>A line is not a valid XPath expression.</summary>
    InvalidXPath,
}

/// <summary>
/// State of a form generated from a plugin's <see cref="SettingsSchema"/>: values with defaults, validation,
/// and secret fields that are written to the secret store instead of the values and never shown back.
/// </summary>
public sealed class SettingsFormModel
{
    private readonly Dictionary<string, string?> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _newSecrets = new(StringComparer.Ordinal);
    private readonly HashSet<string> _storedSecrets;
    private readonly HashSet<string> _removedSecrets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FieldError> _errors = new(StringComparer.Ordinal);

    /// <summary>Creates the form state.</summary>
    /// <param name="schema">Fields to show.</param>
    /// <param name="values">Stored values; missing fields get their defaults.</param>
    /// <param name="storedSecrets">Keys of secret fields that already have a stored value.</param>
    public SettingsFormModel(SettingsSchema schema, IReadOnlyDictionary<string, string?>? values = null, IEnumerable<string>? storedSecrets = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        Schema = schema;
        _storedSecrets = new HashSet<string>(storedSecrets ?? [], StringComparer.Ordinal);
        foreach (var field in schema.Fields.Where(f => f.Kind != SettingKind.Secret))
        {
            _values[field.Key] = values is not null && values.TryGetValue(field.Key, out var value) && value is not null
                ? value
                : DefaultFor(field);
        }
    }

    /// <summary>The form description.</summary>
    public SettingsSchema Schema { get; }

    /// <summary>Validation errors by field key, filled by <see cref="Validate"/>.</summary>
    public IReadOnlyDictionary<string, FieldError> Errors => _errors;

    /// <summary>Raised when a value changes.</summary>
    public event Action? Changed;

    /// <summary>The current value of a non-secret field.</summary>
    public string? Get(string key) => _values.GetValueOrDefault(key);

    /// <summary>Sets a non-secret field and clears its error.</summary>
    public void Set(string key, string? value)
    {
        _values[key] = value;
        _errors.Remove(key);
        Changed?.Invoke();
    }

    /// <summary>Replaces values present in <paramref name="values"/>, for example from a search result.</summary>
    public void Apply(IReadOnlyDictionary<string, string?> values)
    {
        foreach (var field in Schema.Fields.Where(f => f.Kind != SettingKind.Secret))
        {
            if (values.TryGetValue(field.Key, out var value) && value is not null)
            {
                _values[field.Key] = value;
                _errors.Remove(field.Key);
            }
        }

        Changed?.Invoke();
    }

    /// <summary>The newly typed secret, or an empty string.</summary>
    public string GetNewSecret(string key) => _newSecrets.GetValueOrDefault(key, "");

    /// <summary>Remembers a newly typed secret; an empty value keeps the stored one.</summary>
    public void SetNewSecret(string key, string? value)
    {
        if (string.IsNullOrEmpty(value))
            _newSecrets.Remove(key);
        else
        {
            _newSecrets[key] = value;
            _removedSecrets.Remove(key);
        }

        _errors.Remove(key);
        Changed?.Invoke();
    }

    /// <summary>Whether a stored secret exists and is kept.</summary>
    public bool HasStoredSecret(string key) => _storedSecrets.Contains(key) && !_removedSecrets.Contains(key);

    /// <summary>Marks the stored secret for removal on save.</summary>
    public void RemoveStoredSecret(string key)
    {
        _removedSecrets.Add(key);
        _newSecrets.Remove(key);
        Changed?.Invoke();
    }

    /// <summary>Checks every field; returns <c>true</c> when the form can be saved. Normalizes web addresses.</summary>
    public bool Validate()
    {
        _errors.Clear();
        foreach (var field in Schema.Fields)
        {
            if (field.Kind == SettingKind.Secret)
            {
                if (field.Required && !_newSecrets.ContainsKey(field.Key) && !HasStoredSecret(field.Key))
                    _errors[field.Key] = FieldError.Required;
                continue;
            }

            var value = _values.GetValueOrDefault(field.Key)?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                if (field.Required)
                    _errors[field.Key] = FieldError.Required;
                continue;
            }

            switch (field.Kind)
            {
                case SettingKind.Url:
                    if (NormalizeUrl(value) is { } url)
                        _values[field.Key] = url;
                    else
                        _errors[field.Key] = FieldError.InvalidUrl;
                    break;
                case SettingKind.Integer:
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                        _errors[field.Key] = FieldError.InvalidInteger;
                    break;
                case SettingKind.Choice:
                    if (field.Choices.Count > 0 && !field.Choices.Any(c => c.Value == value))
                        _errors[field.Key] = FieldError.InvalidChoice;
                    break;
            }

            if (field.Key == CoreSourceSettings.FullTextExclude
                && Core.Pipeline.FullTextFetcher.ParseExpressions(value).Any(e => Core.Pipeline.FullTextFetcher.CheckExpression(e) is not null))
                _errors[field.Key] = FieldError.InvalidXPath;
        }

        return _errors.Count == 0;
    }

    /// <summary>Non-secret values to store with the source.</summary>
    public SettingsValues ToValues() =>
        new(_values.Select(kv => new KeyValuePair<string, string?>(kv.Key, string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim())));

    /// <summary>Secret changes to write: a new value, or <c>null</c> to remove the stored one.</summary>
    public IReadOnlyDictionary<string, string?> SecretChanges()
    {
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in _removedSecrets.Where(_storedSecrets.Contains))
            changes[key] = null;
        foreach (var (key, value) in _newSecrets)
            changes[key] = value;
        return changes;
    }

    /// <summary>
    /// Accepts an absolute http(s) address, or a bare one such as <c>example.com/feed</c>, to which <c>https://</c>
    /// is added. Returns <c>null</c> for anything else.
    /// </summary>
    public static string? NormalizeUrl(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Any(char.IsWhiteSpace))
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
               && uri.Host.Length > 0
               && (uri.Host.Contains('.', StringComparison.Ordinal) || uri.IsLoopback)
            ? text
            : null;
    }

    private static string? DefaultFor(SettingField field) => field.DefaultValue ?? field.Kind switch
    {
        SettingKind.Boolean => "false",
        SettingKind.Choice => field.Choices.FirstOrDefault()?.Value,
        _ => null,
    };
}
