using System.Text.Json;
using PaperAi.Plugins;

namespace PaperAi.Core.Secrets;

/// <summary>
/// Secrets in a JSON file that only its owner may read (mode 0600 on Linux and macOS), without encryption. Used where
/// the system offers no per-user encryption like DPAPI, as many command-line tools do with their tokens.
/// </summary>
/// <remarks>
/// The file is shared with the Windows store (<c>secrets.json</c> in the data folder): values of this store carry the
/// <see cref="Prefix"/>, other values are not readable here and are left untouched. A data folder moved from Windows
/// therefore asks for its secrets again instead of handing encrypted bytes to a provider as a key.
/// </remarks>
public sealed class PlainFileSecretStore(string path) : ISecretStore
{
    /// <summary>Marks values written by this store.</summary>
    public const string Prefix = "plain:";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc />
    public async Task<string?> GetAsync(string name, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var all = await ReadAsync(ct).ConfigureAwait(false);
            return all.TryGetValue(name, out var stored) && stored.StartsWith(Prefix, StringComparison.Ordinal) && stored.Length > Prefix.Length
                ? stored[Prefix.Length..]
                : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SetAsync(string name, string? value, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var all = await ReadAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(value))
                all.Remove(name);
            else
                all[name] = Prefix + value;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.Delete(temp);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = OwnerOnly;
            // The new file is owner-only from its creation, and the rename gives the target its mode.
            await using (var stream = new FileStream(temp, options))
                await JsonSerializer.SerializeAsync(stream, all, Indented, ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<Dictionary<string, string>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(path))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(stream, cancellationToken: ct).ConfigureAwait(false)
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
