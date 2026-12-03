using PaperAi.Plugins;

namespace PaperAi.Core.Sources;

/// <summary>A view of a secret store where every name gets a prefix; isolates plugins from each other.</summary>
internal sealed class PrefixedSecretStore(ISecretStore inner, string prefix) : ISecretStore
{
    public Task<string?> GetAsync(string name, CancellationToken ct) => inner.GetAsync(prefix + name, ct);

    public Task SetAsync(string name, string? value, CancellationToken ct) => inner.SetAsync(prefix + name, value, ct);
}
