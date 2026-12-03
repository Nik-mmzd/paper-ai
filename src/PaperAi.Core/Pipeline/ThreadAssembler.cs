using PaperAi.Core.Storage;

namespace PaperAi.Core.Pipeline;

/// <summary>Glues replies to the posts they answer.</summary>
public static class ThreadAssembler
{
    /// <summary>
    /// Builds stories from posts of the run (<paramref name="news"/>) and their ancestors loaded as context.
    /// A reply joins its top post if it is at most <paramref name="maxDepth"/> replies away from it; a deeper
    /// reply starts a story of its own, and the counting restarts from it. With depth 0 every post is a story.
    /// Stories without news members are dropped.
    /// </summary>
    public static IReadOnlyList<Story> Build(
        IReadOnlyCollection<StoredItem> news, IReadOnlyCollection<StoredItem> context, int maxDepth)
    {
        var newsIds = news.Select(i => i.Id).ToHashSet();
        if (maxDepth <= 0)
            return news.OrderByDescending(i => i.PublishedAt).Select(i => new Story([i], new HashSet<long>())).ToList();

        var all = news.Concat(context.Where(c => !newsIds.Contains(c.Id)))
            .GroupBy(i => i.Id).Select(g => g.First()).ToList();
        var byKey = all.ToDictionary(i => (i.SourceId, i.ExternalId));

        StoredItem? ParentOf(StoredItem i) =>
            i.ReplyToExternalId is not null && byKey.TryGetValue((i.SourceId, i.ReplyToExternalId), out var p) && p.Id != i.Id
                ? p
                : null;

        var children = all
            .Select(i => (Child: i, Parent: ParentOf(i)))
            .Where(x => x.Parent is not null)
            .GroupBy(x => x.Parent!.Id)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Child).OrderBy(c => c.PublishedAt).ThenBy(c => c.Id).ToList());

        var visited = new HashSet<long>();
        var groups = new List<List<StoredItem>>();
        var pendingRoots = new Queue<StoredItem>(all.Where(i => ParentOf(i) is null).OrderBy(i => i.PublishedAt));

        void Walk(StoredItem root)
        {
            var group = new List<StoredItem>();
            var queue = new Queue<(StoredItem Item, int Depth)>();
            queue.Enqueue((root, 0));
            while (queue.Count > 0)
            {
                var (item, depth) = queue.Dequeue();
                if (!visited.Add(item.Id))
                    continue;
                group.Add(item);
                if (!children.TryGetValue(item.Id, out var kids))
                    continue;
                foreach (var kid in kids)
                {
                    if (depth + 1 <= maxDepth)
                        queue.Enqueue((kid, depth + 1));
                    else
                        pendingRoots.Enqueue(kid);
                }
            }

            groups.Add(group);
        }

        while (pendingRoots.Count > 0)
        {
            var root = pendingRoots.Dequeue();
            if (!visited.Contains(root.Id))
                Walk(root);
        }

        // Members of reply cycles have no root; start from the oldest one.
        foreach (var item in all.OrderBy(i => i.PublishedAt).Where(i => !visited.Contains(i.Id)))
            Walk(item);

        var stories = new List<Story>();
        foreach (var group in groups)
        {
            if (!group.Any(i => newsIds.Contains(i.Id)))
                continue;
            var ordered = group.Take(1).Concat(group.Skip(1).OrderBy(i => i.PublishedAt).ThenBy(i => i.Id)).ToList();
            var contextIds = ordered.Where(i => !newsIds.Contains(i.Id)).Select(i => i.Id).ToHashSet();
            stories.Add(new Story(ordered, contextIds));
        }

        return stories.OrderByDescending(s => s.Anchor.PublishedAt).ToList();
    }
}
