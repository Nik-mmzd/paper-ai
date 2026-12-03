using PaperAi.Plugins;

namespace PaperAi.UI.Forms;

/// <summary>Secret fields of a source live in the secret store, not with the source settings.</summary>
public static class SourceSecrets
{
    /// <summary>Secret store name of a source's secret field.</summary>
    public static string Name(long sourceId, string key) => $"source.{sourceId}.{key}";

    /// <summary>Keys of the schema's secret fields that have a stored value for the source.</summary>
    public static async Task<IReadOnlyList<string>> ListStoredAsync(
        ISecretStore secrets, long sourceId, SettingsSchema schema, CancellationToken ct)
    {
        var stored = new List<string>();
        foreach (var field in schema.Fields.Where(f => f.Kind == SettingKind.Secret))
        {
            if (!string.IsNullOrEmpty(await secrets.GetAsync(Name(sourceId, field.Key), ct)))
                stored.Add(field.Key);
        }

        return stored;
    }

    /// <summary>Writes new values and removes cleared ones.</summary>
    public static async Task SaveAsync(
        ISecretStore secrets, long sourceId, IReadOnlyDictionary<string, string?> changes, CancellationToken ct)
    {
        foreach (var (key, value) in changes)
            await secrets.SetAsync(Name(sourceId, key), value, ct);
    }
}
