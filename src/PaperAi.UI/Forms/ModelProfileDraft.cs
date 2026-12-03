using PaperAi.Core.Llm;
using PaperAi.Core.Settings;
using PaperAi.Plugins;

namespace PaperAi.UI.Forms;

/// <summary>
/// A model preset being edited. The API key is never read into the form: the draft only knows whether one is
/// stored, holds a newly typed key, or remembers that the stored key should be removed.
/// </summary>
public sealed class ModelProfileDraft
{
    /// <summary>Creates a draft from stored settings.</summary>
    /// <param name="profileName">Identifier of the preset; names its key in the secret store.</param>
    /// <param name="profile">Stored profile.</param>
    /// <param name="hasStoredKey">Whether the secret store has a key for the profile.</param>
    public ModelProfileDraft(string profileName, ModelProfile profile, bool hasStoredKey)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ProfileName = profileName;
        Provider = ProviderPresets.Find(profile.Provider)?.Id ?? ProviderPresets.Custom;
        BaseUrl = profile.BaseUrl;
        Model = profile.Model;
        PromptPrice = profile.PromptPricePerMillion;
        CompletionPrice = profile.CompletionPricePerMillion;
        HasStoredKey = hasStoredKey;
    }

    /// <summary>Preset identifier; also selects the secret holding the key.</summary>
    public string ProfileName { get; }

    /// <summary>Name of the preset shown to the user; empty takes one made of the provider and the model.</summary>
    public string Name { get; set; } = "";

    /// <summary>Maximum parallel requests of the preset.</summary>
    public int MaxParallelRequests { get; set; } = 4;

    /// <summary>A draft of a stored preset; a name made of the provider and the model stays empty, so it follows them.</summary>
    public static ModelProfileDraft FromPreset(ModelPreset preset, bool hasStoredKey)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var name = preset.Name == ModelPreset.SuggestName(preset) ? "" : preset.Name;
        return new ModelProfileDraft(preset.Id, preset, hasStoredKey) { Name = name, MaxParallelRequests = preset.MaxParallelRequests };
    }

    /// <summary>A draft of a new preset with a new identifier.</summary>
    public static ModelProfileDraft NewPreset() => new(ModelPreset.NewId(), new ModelProfile(), hasStoredKey: false);

    /// <summary>Provider preset id or <see cref="ProviderPresets.Custom"/>.</summary>
    public string Provider { get; private set; }

    /// <summary>API address.</summary>
    public string BaseUrl { get; private set; }

    /// <summary>Model identifier.</summary>
    public string Model { get; set; }

    /// <summary>Price of input tokens per million, US dollars; empty means "ask the provider".</summary>
    public decimal? PromptPrice { get; set; }

    /// <summary>Price of output tokens per million, US dollars; empty means "ask the provider".</summary>
    public decimal? CompletionPrice { get; set; }

    /// <summary>A key typed by the user; empty keeps the stored one.</summary>
    public string NewApiKey { get; set; } = "";

    /// <summary>Whether a key is stored for the profile.</summary>
    public bool HasStoredKey { get; private set; }

    /// <summary>The stored key is to be removed on save.</summary>
    public bool RemoveStoredKey { get; set; }

    /// <summary>The selected preset.</summary>
    public ProviderPreset? Preset => ProviderPresets.Find(Provider);

    /// <summary>Whether the stored key stays after saving.</summary>
    public bool KeyIsKept => HasStoredKey && !RemoveStoredKey;

    /// <summary>Secret store name of the key.</summary>
    public string SecretName => ModelSettings.ApiKeySecretName(ProfileName);

    /// <summary>
    /// Selects a provider; a preset fills in its address and clears the model, because model names differ
    /// between providers.
    /// </summary>
    public void ChooseProvider(string providerId)
    {
        var preset = ProviderPresets.Find(providerId);
        var id = preset?.Id ?? ProviderPresets.Custom;
        if (id == Provider)
            return;
        Provider = id;
        if (preset is not null && preset.Id != ProviderPresets.Custom)
        {
            BaseUrl = preset.BaseUrl;
            Model = "";
        }
    }

    /// <summary>Sets the address; the provider follows it (a preset address selects the preset, any other is custom).</summary>
    public void SetBaseUrl(string? value)
    {
        BaseUrl = value ?? "";
        var trimmed = BaseUrl.Trim().TrimEnd('/');
        var match = ProviderPresets.All.FirstOrDefault(p =>
            p.Id != ProviderPresets.Custom && string.Equals(p.BaseUrl.TrimEnd('/'), trimmed, StringComparison.OrdinalIgnoreCase));
        Provider = match?.Id ?? ProviderPresets.Custom;
    }

    /// <summary>The profile as entered.</summary>
    public ModelProfile ToProfile() => new()
    {
        Provider = Provider,
        BaseUrl = BaseUrl.Trim(),
        Model = Model.Trim(),
        PromptPricePerMillion = PromptPrice,
        CompletionPricePerMillion = CompletionPrice,
    };

    /// <summary>The preset as entered.</summary>
    public ModelPreset ToPreset()
    {
        var profile = ToProfile();
        return new ModelPreset
        {
            Id = ProfileName,
            Name = string.IsNullOrWhiteSpace(Name) ? ModelPreset.SuggestName(profile) : Name.Trim(),
            Provider = profile.Provider,
            BaseUrl = profile.BaseUrl,
            Model = profile.Model,
            PromptPricePerMillion = profile.PromptPricePerMillion,
            CompletionPricePerMillion = profile.CompletionPricePerMillion,
            MaxParallelRequests = MaxParallelRequests,
        };
    }

    /// <summary>The key to use for requests made before saving: the typed one, else the stored one unless removed.</summary>
    public async Task<string?> ResolveKeyAsync(ISecretStore secrets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (!string.IsNullOrWhiteSpace(NewApiKey))
            return NewApiKey.Trim();
        return KeyIsKept ? await secrets.GetAsync(SecretName, ct) : null;
    }

    /// <summary>Writes a typed key or removes the stored one, then clears the typed value.</summary>
    public async Task SaveKeyAsync(ISecretStore secrets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (!string.IsNullOrWhiteSpace(NewApiKey))
        {
            await secrets.SetAsync(SecretName, NewApiKey.Trim(), ct);
            HasStoredKey = true;
        }
        else if (RemoveStoredKey && HasStoredKey)
        {
            await secrets.SetAsync(SecretName, null, ct);
            HasStoredKey = false;
        }

        NewApiKey = "";
        RemoveStoredKey = false;
    }

    /// <summary>A value that changes whenever the draft changes; for unsaved-changes detection.</summary>
    public string Snapshot() =>
        string.Join('\u001f', Name.Trim(), MaxParallelRequests, Provider, BaseUrl.Trim(), Model.Trim(), string.IsNullOrWhiteSpace(NewApiKey) ? "" : "key", RemoveStoredKey ? "remove" : "",
            PromptPrice?.ToString(System.Globalization.CultureInfo.InvariantCulture), CompletionPrice?.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
