using System.Collections.Concurrent;
using PaperAi.Plugins;

namespace PaperAi.Core.Secrets;

/// <summary>Secrets kept in memory only; for tests and for secrets that must not persist.</summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<string?> GetAsync(string name, CancellationToken ct) =>
        Task.FromResult(_values.TryGetValue(name, out var v) ? v : null);

    /// <inheritdoc />
    public Task SetAsync(string name, string? value, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(value))
            _values.TryRemove(name, out _);
        else
            _values[name] = value;
        return Task.CompletedTask;
    }
}

/// <summary>
/// Reads selected secrets from environment variables and delegates the rest. Used by developer tools,
/// so that an API key never has to be written to disk.
/// </summary>
public sealed class EnvironmentSecretStore(IReadOnlyDictionary<string, string> secretToVariable, ISecretStore fallback) : ISecretStore
{
    /// <inheritdoc />
    public Task<string?> GetAsync(string name, CancellationToken ct)
    {
        if (secretToVariable.TryGetValue(name, out var variable))
        {
            var value = Environment.GetEnvironmentVariable(variable);
            return Task.FromResult(string.IsNullOrEmpty(value) ? null : value);
        }

        return fallback.GetAsync(name, ct);
    }

    /// <inheritdoc />
    public Task SetAsync(string name, string? value, CancellationToken ct) =>
        secretToVariable.ContainsKey(name)
            ? throw new InvalidOperationException($"Secret '{name}' comes from an environment variable and cannot be changed.")
            : fallback.SetAsync(name, value, ct);
}
