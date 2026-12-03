using System.Web;
using PaperAi.Core.Text;

namespace PaperAi.Core.Pipeline;

/// <summary>A story that passed the model, with what the pipeline knows about it.</summary>
public sealed record AnalyzedStory(Story Story, Analysis Analysis, string SourceName);

/// <summary>A representative story and the stories that repeat it.</summary>
public sealed record DuplicateGroup(AnalyzedStory Main, IReadOnlyList<AnalyzedStory> Repeats);

/// <summary>
/// Finds obvious repeats without the model: the same article address, a post that links to another story's
/// article, the same Telegram message, or nearly identical text.
/// </summary>
public static class DuplicateDetector
{
    private const double TextSimilarityThreshold = 0.8;
    private const int ShingleSize = 3;

    /// <summary>Groups repeats; every story ends up in exactly one group.</summary>
    public static IReadOnlyList<DuplicateGroup> Group(IReadOnlyList<AnalyzedStory> stories)
    {
        var n = stories.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int x) => parent[x] == x ? x : parent[x] = Find(parent[x]);
        void Union(int a, int b) => parent[Find(a)] = Find(b);

        var boilerplate = FindBoilerplateLinks(stories);
        var info = stories.Select(s => Describe(s, boilerplate)).ToList();

        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Find(i) != Find(j) && AreRepeats(info[i], info[j]))
                    Union(i, j);
            }
        }

        return Enumerable.Range(0, n)
            .GroupBy(Find)
            .Select(g =>
            {
                var members = g.Select(i => stories[i])
                    .OrderByDescending(s => s.Analysis.Importance)
                    .ThenByDescending(s => s.Story.Anchor.BestText.Length)
                    .ThenBy(s => s.Story.Anchor.PublishedAt)
                    .ToList();
                return new DuplicateGroup(members[0], members.Skip(1).ToList());
            })
            .ToList();
    }

    private sealed record StoryInfo(
        long SourceId,
        string? OwnUrl,
        IReadOnlySet<string> Links,
        IReadOnlySet<string> TelegramPosts,
        string NormalizedText,
        IReadOnlySet<string> Shingles);

    private static bool AreRepeats(StoryInfo a, StoryInfo b)
    {
        // The same article, or one post links to the other's article.
        if (a.OwnUrl is not null && (a.OwnUrl == b.OwnUrl || b.Links.Contains(a.OwnUrl)))
            return true;
        if (b.OwnUrl is not null && a.Links.Contains(b.OwnUrl))
            return true;

        // The same Telegram message forwarded or quoted.
        if (a.TelegramPosts.Overlaps(b.TelegramPosts))
            return true;

        // Short "here is an article" posts from different sources sharing their link.
        if (a.SourceId != b.SourceId && a.Links.Count is > 0 and <= 3 && b.Links.Count is > 0 and <= 3 && a.Links.Overlaps(b.Links))
            return true;

        // Nearly the same text.
        if (a.NormalizedText.Length >= 15 && a.NormalizedText == b.NormalizedText)
            return true;
        if (a.Shingles.Count >= 5 && b.Shingles.Count >= 5)
        {
            var intersection = a.Shingles.Count(b.Shingles.Contains);
            var union = a.Shingles.Count + b.Shingles.Count - intersection;
            if (union > 0 && (double)intersection / union >= TextSimilarityThreshold)
                return true;
        }

        return false;
    }

    private static StoryInfo Describe(AnalyzedStory s, IReadOnlySet<(long, string)> boilerplate)
    {
        var anchor = s.Story.Anchor;
        var own = anchor.Url is null ? null : NormalizeUrl(anchor.Url);
        var links = s.Story.NewsItems
            .SelectMany(i => i.Links)
            .Select(NormalizeUrl)
            .Where(l => l is not null && !boilerplate.Contains((anchor.SourceId, l)) && IsSpecific(l))
            .Select(l => l!)
            .Where(l => l != own)
            .ToHashSet();
        var telegram = links.Where(IsTelegramPost).ToHashSet();
        var text = TextTools.NormalizeForComparison(anchor.BestText);
        return new StoryInfo(anchor.SourceId, own, links, telegram, text, Shingles(text));
    }

    /// <summary>Links that a source puts into many of its posts (channel promos, footers) say nothing about the story.</summary>
    private static HashSet<(long, string)> FindBoilerplateLinks(IReadOnlyList<AnalyzedStory> stories)
    {
        return stories
            .SelectMany(s => s.Story.NewsItems.SelectMany(i => i.Links)
                .Select(NormalizeUrl).Where(l => l is not null).Distinct()
                .Select(l => (s.Story.SourceId, l!)))
            .GroupBy(x => x)
            .Where(g => g.Count() >= 3)
            .Select(g => g.Key)
            .ToHashSet();
    }

    /// <summary>Host without <c>www.</c>, path without trailing slash, query without tracking parameters; no scheme or fragment.</summary>
    internal static string? NormalizeUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];
        if (host == "telegram.me")
            host = "t.me";
        var path = uri.AbsolutePath.TrimEnd('/');
        var query = HttpUtility.ParseQueryString(uri.Query);
        var kept = query.AllKeys
            .Where(k => k is not null && !IsTrackingParameter(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => $"{k}={query[k]}")
            .ToList();
        return kept.Count == 0 ? host + path : host + path + "?" + string.Join("&", kept);
    }

    private static bool IsTrackingParameter(string key) =>
        key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || key.Equals("erid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("fbclid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("gclid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("yclid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("ref", StringComparison.OrdinalIgnoreCase);

    /// <summary>Home pages, channel roots and invite links are not specific to a story.</summary>
    private static bool IsSpecific(string? normalized)
    {
        if (normalized is null)
            return false;
        var slash = normalized.IndexOf('/');
        if (slash < 0)
            return normalized.Contains('?');
        var host = normalized[..slash];
        var segments = normalized[(slash + 1)..].Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (host == "t.me")
            return segments.Length >= 2 && segments[0] is not ("addlist" or "joinchat" or "share" or "boost") && !segments[0].StartsWith('+');
        return segments.Length > 0;
    }

    private static bool IsTelegramPost(string normalized)
    {
        if (!normalized.StartsWith("t.me/", StringComparison.Ordinal))
            return false;
        var segments = normalized[5..].Split('?')[0].Split('/');
        return segments.Length >= 2 && long.TryParse(segments[^1], out _);
    }

    private static HashSet<string> Shingles(string normalized)
    {
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + ShingleSize <= words.Length; i++)
            set.Add(string.Join(' ', words, i, ShingleSize));
        return set;
    }
}
