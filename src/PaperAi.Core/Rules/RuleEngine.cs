using System.Text.RegularExpressions;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Rules;

/// <summary>Verdict of the free rules for one post.</summary>
/// <param name="IsAd">The post is an ad.</param>
/// <param name="Reason">Why, in the stored form of <see cref="RuleReason"/>; <c>null</c> when the post passed.</param>
public sealed record RuleVerdict(bool IsAd, string? Reason)
{
    public static RuleVerdict Pass { get; } = new(false, null);

    public const string PassValue = "pass";
    public const string AdValue = "ad";
}

/// <summary>Free ad filters: erid marking, phrases and link fragments.</summary>
public sealed partial class RuleEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private readonly bool _erid;
    private readonly List<(string Pattern, Regex Regex)> _textRules = [];
    private readonly List<string> _linkRules;

    /// <summary>Compiles the rules. Invalid regular expressions are reported in <see cref="Errors"/> and ignored.</summary>
    public RuleEngine(FilterSettings settings)
    {
        _erid = settings.EridEnabled;
        foreach (var pattern in settings.TextPatterns)
        {
            try
            {
                _textRules.Add((pattern, CompilePhrase(pattern)));
            }
            catch (ArgumentException e)
            {
                Errors.Add($"{pattern}: {e.Message}");
                InvalidPatterns.Add(pattern);
            }
        }

        _linkRules = settings.LinkPatterns.ToList();
    }

    /// <summary>Patterns that could not be compiled, with the reason; for the log.</summary>
    public List<string> Errors { get; } = [];

    /// <summary>Patterns that could not be compiled, as entered; for the interface.</summary>
    public List<string> InvalidPatterns { get; } = [];

    /// <summary>Evaluates a single post on its own.</summary>
    public RuleVerdict Evaluate(StoredItem item)
    {
        if (_erid)
        {
            var erid = FindEridInText(item.Title) ?? FindEridInText(item.Text);
            if (erid is not null)
                return Ad(new RuleReason(RuleReasonKind.EridInText, erid));

            foreach (var link in item.Url is null ? item.Links : item.Links.Prepend(item.Url))
            {
                if (LinkHasErid(link))
                    return Ad(new RuleReason(RuleReasonKind.EridInLink, Shorten(link)));
            }
        }

        var text = item.Title is null ? item.Text : item.Title + "\n" + item.Text;
        foreach (var (pattern, regex) in _textRules)
        {
            try
            {
                if (regex.IsMatch(text))
                    return Ad(new RuleReason(RuleReasonKind.Phrase, pattern));
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological user pattern must not stop the run.
            }
        }

        foreach (var pattern in _linkRules)
        {
            var hit = item.Links.FirstOrDefault(l => l.Contains(pattern, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
                return Ad(new RuleReason(RuleReasonKind.Link, pattern, Shorten(hit)));
        }

        return RuleVerdict.Pass;
    }

    /// <summary>
    /// Evaluates every member of the stories. A reply with erid also marks the post it answers.
    /// Returns verdicts by item id.
    /// </summary>
    public IReadOnlyDictionary<long, RuleVerdict> Evaluate(IReadOnlyList<Story> stories)
    {
        var verdicts = new Dictionary<long, RuleVerdict>();
        foreach (var story in stories)
        {
            foreach (var item in story.Items)
                verdicts[item.Id] = Evaluate(item);

            var byExternalId = story.Items.ToDictionary(i => i.ExternalId);
            foreach (var reply in story.Items.Skip(1))
            {
                var own = verdicts[reply.Id];
                if (!own.IsAd || RuleReason.Parse(own.Reason!).Kind is not (RuleReasonKind.EridInText or RuleReasonKind.EridInLink))
                    continue;
                if (reply.ReplyToExternalId is null || !byExternalId.TryGetValue(reply.ReplyToExternalId, out var parent))
                    continue;
                if (!verdicts[parent.Id].IsAd)
                    verdicts[parent.Id] = Ad(new RuleReason(RuleReasonKind.ReplyHasErid, reply.ExternalId));
            }
        }

        return verdicts;
    }

    /// <summary>Returns the erid token found in the text, or <c>null</c>.</summary>
    public static string? FindEridInText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        for (var m = EridInText().Match(text); m.Success; m = m.NextMatch())
        {
            // Marking tokens are generated ids; ordinary words after "erid" ("the erid system") are not.
            var token = m.Groups[1].Value;
            if (token.Any(char.IsDigit) || token[1..].Any(char.IsUpper))
                return token;
        }

        return null;
    }

    /// <summary>Whether an address carries an erid parameter.</summary>
    public static bool LinkHasErid(string link)
    {
        var decoded = link;
        try
        {
            decoded = Uri.UnescapeDataString(link);
        }
        catch (UriFormatException)
        {
        }

        return EridInLink().IsMatch(decoded);
    }

    /// <summary>
    /// A phrase matches as whole words, ignoring case. An entry wrapped in slashes is a regular expression.
    /// </summary>
    internal static Regex CompilePhrase(string pattern)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (pattern.Length > 2 && pattern.StartsWith('/') && pattern.EndsWith('/'))
            return new Regex(pattern[1..^1], options, RegexTimeout);

        var escaped = Regex.Escape(pattern);
        var start = char.IsLetterOrDigit(pattern[0]) || pattern[0] == '#' ? @"(?<![\p{L}\p{N}_#])" : "";
        var end = char.IsLetterOrDigit(pattern[^1]) ? @"(?![\p{L}\p{N}_])" : "";
        return new Regex(start + escaped + end, options, RegexTimeout);
    }

    private static RuleVerdict Ad(RuleReason reason) => new(true, reason.ToString());

    private static string Shorten(string link) => link.Length <= 120 ? link : link[..117] + "...";

    [GeneratedRegex(@"(?<![\p{L}\p{N}])erid\s*[:=№#-]?\s*([A-Za-z0-9]{5,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EridInText();

    [GeneratedRegex(@"[?&#;]erid=[^&#\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EridInLink();
}
