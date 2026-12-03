using PaperAi.Core.Storage;

namespace PaperAi.Core.Pipeline;

/// <summary>
/// One news story: a post with its glued replies and, if needed, ancestors pulled in as context.
/// </summary>
public sealed class Story
{
    internal Story(IReadOnlyList<StoredItem> items, IReadOnlySet<long> contextIds)
    {
        Items = items;
        ContextIds = contextIds;
        Anchor = items.First(i => !contextIds.Contains(i.Id));
    }

    /// <summary>Thread members: the top post first, then replies in publication order.</summary>
    public IReadOnlyList<StoredItem> Items { get; private set; }

    /// <summary>Members that are context only: outside the window or already published.</summary>
    public IReadOnlySet<long> ContextIds { get; }

    /// <summary>The first member that is news in this run; the analysis result is stored on it.</summary>
    public StoredItem Anchor { get; private set; }

    /// <summary>Members that are news in this run.</summary>
    public IEnumerable<StoredItem> NewsItems => Items.Where(i => !ContextIds.Contains(i.Id));

    /// <summary>Source of the story.</summary>
    public long SourceId => Anchor.SourceId;

    /// <summary>Removes members (for example replies that are ads). The story must keep at least one news member.</summary>
    internal void Remove(IReadOnlySet<long> ids)
    {
        Items = Items.Where(i => !ids.Contains(i.Id)).ToList();
        Anchor = Items.First(i => !ContextIds.Contains(i.Id));
    }

    /// <summary>Replaces a member with an updated copy (for example after downloading the full text).</summary>
    internal void Replace(StoredItem updated)
    {
        Items = Items.Select(i => i.Id == updated.Id ? updated : i).ToList();
        if (Anchor.Id == updated.Id)
            Anchor = updated;
    }

    /// <summary>All addresses of the story: post links and the links found in posts.</summary>
    public IEnumerable<string> AllUrls() =>
        NewsItems.SelectMany(i => i.Url is null ? i.Links : i.Links.Prepend(i.Url));
}
