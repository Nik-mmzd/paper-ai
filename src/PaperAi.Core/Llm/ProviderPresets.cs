namespace PaperAi.Core.Llm;

/// <summary>A ready-made provider for the model settings screen.</summary>
/// <param name="Id">Stored in <c>ModelProfile.Provider</c>.</param>
/// <param name="Name">Display name.</param>
/// <param name="BaseUrl">OpenAI-compatible API address.</param>
/// <param name="RequiresKey">Whether requests need an API key.</param>
/// <param name="KeyUrl">Where to get a key.</param>
public sealed record ProviderPreset(string Id, string Name, string BaseUrl, bool RequiresKey, string? KeyUrl);

/// <summary>Known providers. Addresses are checked against provider documentation (see PLAN.md §17).</summary>
public static class ProviderPresets
{
    public const string Custom = "custom";

    public static IReadOnlyList<ProviderPreset> All { get; } =
    [
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", true, "https://openrouter.ai/keys"),
        new("ollama", "Ollama", "http://localhost:11434/v1", false, null),
        new("opencode", "OpenCode", "https://opencode.ai/inference/openai/v1", true, "https://opencode.ai"),
        new("anthropic", "Anthropic", "https://api.anthropic.com/v1", true, "https://console.anthropic.com/settings/keys"),
        new(Custom, "Custom address", "", false, null),
    ];

    public static ProviderPreset? Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
