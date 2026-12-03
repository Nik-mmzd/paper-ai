namespace PaperAi.Plugins;

/// <summary>
/// A source of news items: RSS, Telegram or anything else. The core renders all forms
/// from the schemas the plugin exposes; plugins do not bring their own UI.
/// </summary>
public interface ISourcePlugin
{
    /// <summary>Identifier, display name and version.</summary>
    PluginInfo Info { get; }

    /// <summary>Settings shared by all sources of this plugin (for example API credentials).</summary>
    SettingsSchema PluginSettings { get; }

    /// <summary>Settings of a single source (for example the feed address).</summary>
    SettingsSchema SourceSettings { get; }

    /// <summary>Called once after loading, before any other member except the metadata properties.</summary>
    Task InitializeAsync(IPluginHost host, CancellationToken ct);

    /// <summary>Whether the plugin needs the user to sign in before it can fetch.</summary>
    Task<AuthState> GetAuthStateAsync(CancellationToken ct);

    /// <summary>
    /// Advances step-by-step authorization. The first call receives <c>null</c>; each next call
    /// receives the user's answer to the prompt returned by the previous step.
    /// </summary>
    Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct);

    /// <summary>Finds sources by a free-form query. Plugins without search return an empty sequence.</summary>
    IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, CancellationToken ct);

    /// <summary>
    /// Fetches items newer than <see cref="FetchRequest.Cursor"/> and not older than
    /// <see cref="FetchRequest.NotBefore"/>. Returning items the core already has is harmless.
    /// </summary>
    Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct);
}
