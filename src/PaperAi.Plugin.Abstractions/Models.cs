namespace PaperAi.Plugins;

/// <summary>Plugin metadata.</summary>
/// <param name="Id">Stable identifier, for example <c>rss</c>. Stored with every source.</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">Plugin version, free-form.</param>
/// <param name="Description">Optional one-line description.</param>
public sealed record PluginInfo(string Id, LocalizedText Name, string Version, LocalizedText? Description = null)
{
    /// <summary>What to type into the source search, shown under it; the core has a general hint for plugins without one.</summary>
    public LocalizedText? SearchHint { get; init; }

    /// <summary>
    /// GitHub repository with the plugin's releases, <c>owner/name</c>. When set, the core compares the latest
    /// release tag (<c>v1.2.3</c> or <c>1.2.3</c>) with <see cref="Version"/> and tells the user about a newer one.
    /// Plugins shipped with the application leave it empty: they are updated together with it.
    /// </summary>
    public string? UpdateRepository { get; init; }
}

/// <summary>A configured source as the core passes it to the plugin.</summary>
/// <param name="Id">Core-side identifier of the source.</param>
/// <param name="Name">Display name chosen by the user.</param>
/// <param name="Settings">Values for the fields of <see cref="ISourcePlugin.SourceSettings"/>.</param>
public sealed record SourceConfig(long Id, string Name, SettingsValues Settings);

/// <summary>A source found by <see cref="ISourcePlugin.SearchSourcesAsync"/>.</summary>
/// <param name="Title">Display name.</param>
/// <param name="Description">Optional details: subscriber count, address and so on.</param>
/// <param name="Settings">Source settings that select this candidate.</param>
public sealed record SourceCandidate(string Title, string? Description, SettingsValues Settings);

/// <summary>What to fetch.</summary>
/// <param name="Cursor">Opaque value from the previous <see cref="FetchResult.NewCursor"/>; <c>null</c> on the first fetch.</param>
/// <param name="NotBefore">Items published earlier are not needed.</param>
/// <param name="MaxItems">
/// Upper bound on returned items; the freshest ones are preferred. A collection for a period may ask for a large
/// number (10 000) to get everything of the period, within the plugin's own limits.
/// </param>
/// <param name="MaxThreadDepth">How many ancestors of a reply may be pulled in as context; 0 disables threads.</param>
public sealed record FetchRequest(string? Cursor, DateTimeOffset NotBefore, int MaxItems, int MaxThreadDepth)
{
    /// <summary>
    /// Items published later are not needed: set when the user collects news of a period in the past, <c>null</c>
    /// otherwise. A source that can read its history from a given moment should start there, so that the freshest
    /// items of the period, not of today, fill <see cref="MaxItems"/>. The cursor is <c>null</c> in that case, and
    /// the core does not keep the returned one. Plugins that ignore it still work: the core drops later items.
    /// </summary>
    public DateTimeOffset? NotAfter { get; init; }
}

/// <summary>Fetched items and the cursor to pass next time.</summary>
/// <param name="Items">Fetched items in any order.</param>
/// <param name="NewCursor">Opaque cursor; <c>null</c> keeps the previous one.</param>
public sealed record FetchResult(IReadOnlyList<NewsItem> Items, string? NewCursor);

/// <summary>A single post or article.</summary>
/// <param name="ExternalId">Identifier unique within the source and stable across fetches.</param>
/// <param name="PublishedAt">Publication time.</param>
/// <param name="Url">Link to the original, if any.</param>
/// <param name="Title">Title, if the source has titles.</param>
/// <param name="Text">Plain text of the post.</param>
/// <param name="Links">All addresses found in the post, including hidden links and buttons.</param>
/// <param name="ReplyToExternalId">The post this one replies to, for reply threads.</param>
/// <param name="ContextOnly">The item is an ancestor outside the window, pulled in only as context.</param>
/// <param name="NeedsFullText">The text is only a preview; the core should download the article at <paramref name="Url"/>.</param>
public sealed record NewsItem(
    string ExternalId,
    DateTimeOffset PublishedAt,
    string? Url,
    string? Title,
    string Text,
    IReadOnlyList<string> Links,
    string? ReplyToExternalId,
    bool ContextOnly,
    bool NeedsFullText);
