using PaperAi.Core.Llm;
using PaperAi.Core.Secrets;
using PaperAi.Core.Settings;
using PaperAi.UI.Forms;

namespace PaperAi.UI.Tests;

public class ModelProfileDraftTests
{
    private static ModelProfileDraft Draft(bool hasKey = false) => new(
        ModelSettings.CheapProfileName,
        new ModelProfile { Provider = "ollama", BaseUrl = "http://localhost:11434/v1", Model = "qwen3.5:4b" },
        hasKey);

    [Fact]
    public void Choosing_a_preset_fills_the_address()
    {
        var draft = Draft();

        draft.ChooseProvider("openrouter");

        Assert.Equal("openrouter", draft.Provider);
        Assert.Equal("https://openrouter.ai/api/v1", draft.BaseUrl);
        Assert.Equal("", draft.Model);
    }

    [Fact]
    public void Choosing_the_same_provider_keeps_the_model()
    {
        var draft = Draft();

        draft.ChooseProvider("ollama");

        Assert.Equal("qwen3.5:4b", draft.Model);
    }

    [Fact]
    public void Custom_keeps_the_address_and_typing_follows_presets()
    {
        var draft = Draft();

        draft.ChooseProvider(ProviderPresets.Custom);
        Assert.Equal("http://localhost:11434/v1", draft.BaseUrl);

        draft.SetBaseUrl("http://192.168.1.5:11434/v1");
        Assert.Equal(ProviderPresets.Custom, draft.Provider);

        draft.SetBaseUrl("https://openrouter.ai/api/v1/");
        Assert.Equal("openrouter", draft.Provider);
    }

    [Fact]
    public async Task Typed_key_is_used_and_saved_stored_key_is_never_shown()
    {
        var secrets = new MemorySecretStore();
        await secrets.SetAsync(ModelSettings.ApiKeySecretName(ModelSettings.CheapProfileName), "stored", CancellationToken.None);
        var draft = Draft(hasKey: true);

        Assert.Equal("", draft.NewApiKey);
        Assert.Equal("stored", await draft.ResolveKeyAsync(secrets, CancellationToken.None));

        draft.NewApiKey = " typed ";
        Assert.Equal("typed", await draft.ResolveKeyAsync(secrets, CancellationToken.None));
        await draft.SaveKeyAsync(secrets, CancellationToken.None);

        Assert.Equal("typed", await secrets.GetAsync(draft.SecretName, CancellationToken.None));
        Assert.Equal("", draft.NewApiKey);
        Assert.True(draft.HasStoredKey);
    }

    [Fact]
    public async Task Removing_the_key_takes_effect_on_save()
    {
        var secrets = new MemorySecretStore();
        await secrets.SetAsync(ModelSettings.ApiKeySecretName(ModelSettings.CheapProfileName), "stored", CancellationToken.None);
        var draft = Draft(hasKey: true);

        draft.RemoveStoredKey = true;
        Assert.Null(await draft.ResolveKeyAsync(secrets, CancellationToken.None));
        Assert.Equal("stored", await secrets.GetAsync(draft.SecretName, CancellationToken.None));

        await draft.SaveKeyAsync(secrets, CancellationToken.None);
        Assert.Null(await secrets.GetAsync(draft.SecretName, CancellationToken.None));
        Assert.False(draft.HasStoredKey);
    }

    [Fact]
    public void Snapshot_changes_with_the_draft()
    {
        var draft = Draft();
        var before = draft.Snapshot();

        draft.Model = "other";
        Assert.NotEqual(before, draft.Snapshot());
    }
}
