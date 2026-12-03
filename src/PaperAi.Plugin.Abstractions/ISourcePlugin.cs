namespace PaperAi.Plugins;

/// <summary>
/// What every plugin has: metadata, shared settings, initialization and optional step-by-step sign-in. The core
/// renders all forms from the schemas the plugin exposes; plugins do not bring their own UI. A plugin is a
/// <see cref="ISourcePlugin"/> or a <see cref="IArticlePlugin"/>.
/// </summary>
public interface IPlugin
{
    /// <summary>Identifier, display name and version.</summary>
    PluginInfo Info { get; }

    /// <summary>Settings shared by the whole plugin (for example API credentials).</summary>
    SettingsSchema PluginSettings { get; }

    /// <summary>Called once after loading, before any other member except the metadata properties.</summary>
    Task InitializeAsync(IPluginHost host, CancellationToken ct);

    /// <summary>Whether the plugin needs the user to sign in before it can work. By default it does not.</summary>
    Task<AuthState> GetAuthStateAsync(CancellationToken ct) => Task.FromResult(AuthState.NotRequired);

    /// <summary>
    /// Advances step-by-step authorization. The first call receives <c>null</c>; each next call
    /// receives the user's answer to the prompt returned by the previous step.
    /// </summary>
    Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct) => Task.FromResult(AuthStep.Done());
}

/// <summary>A source of news items: RSS, Telegram or anything else.</summary>
public interface ISourcePlugin : IPlugin
{
    /// <summary>Settings of a single source (for example the feed address).</summary>
    SettingsSchema SourceSettings { get; }

    /// <summary>Finds sources by a free-form query. Plugins without search return an empty sequence.</summary>
    IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, CancellationToken ct);

    /// <summary>
    /// Fetches items newer than <see cref="FetchRequest.Cursor"/> and not older than
    /// <see cref="FetchRequest.NotBefore"/>. Returning items the core already has is harmless.
    /// </summary>
    Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct);
}

/// <summary>
/// Downloads article pages the core cannot read itself, for example from sites that let only browsers in or that
/// build the page with scripts. The core asks article plugins in turn, only after its own download of an item with
/// <see cref="NewsItem.NeedsFullText"/> failed, and extracts the article from the returned page as usual (including
/// the exclusions of the source). The application itself does not bypass site protection; a plugin is the user's
/// choice and responsibility.
/// </summary>
public interface IArticlePlugin : IPlugin
{
    /// <summary>
    /// Returns the page, or <c>null</c> to let the next plugin try (for example, a site the plugin does not handle).
    /// The core may call this for several articles at once; a plugin that can load only one page at a time queues
    /// the calls itself. Exceptions are logged and treated as <c>null</c>.
    /// </summary>
    Task<ArticlePage?> GetPageAsync(ArticleRequest request, CancellationToken ct);
}

/// <summary>Why the core asks an article plugin.</summary>
public enum ArticleProblem
{
    /// <summary>The site answered with an anti-bot check page that only a browser can pass.</summary>
    Blocked,

    /// <summary>The page was downloaded, but no article was found in it (for example, it is built by scripts).</summary>
    NoArticle,

    /// <summary>The site refused the request (for example HTTP 403 or 429).</summary>
    Refused,
}

/// <summary>An article page the core wants.</summary>
/// <param name="Url">Address of the article.</param>
/// <param name="Problem">What went wrong with the core's own download.</param>
public sealed record ArticleRequest(Uri Url, ArticleProblem Problem);

/// <summary>A downloaded page.</summary>
/// <param name="Html">The page markup, as a browser has it after running the page's scripts if the plugin can.</param>
/// <param name="FinalUrl">The address after redirects; <c>null</c> means <see cref="ArticleRequest.Url"/>.</param>
public sealed record ArticlePage(string Html, Uri? FinalUrl = null);
