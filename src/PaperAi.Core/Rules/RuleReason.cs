namespace PaperAi.Core.Rules;

/// <summary>Which rule marked a post as an ad.</summary>
public enum RuleReasonKind
{
    /// <summary>An ad marking token (erid) in the title or text.</summary>
    EridInText,
    /// <summary>An erid parameter in one of the links.</summary>
    EridInLink,
    /// <summary>A phrase or regular expression from the phrase list.</summary>
    Phrase,
    /// <summary>A fragment from the link list.</summary>
    Link,
    /// <summary>A reply to the post carries erid.</summary>
    ReplyHasErid,
    /// <summary>A reason this version does not recognise.</summary>
    Other,
}

/// <summary>
/// Why the rules marked a post as an ad. Stored in <c>items.rule_reason</c> as a short English text, which stays
/// readable in the database and in logs; the interface parses it back to show a translated reason.
/// </summary>
/// <param name="Kind">Which rule fired.</param>
/// <param name="Detail">The token, the pattern, or the reply id.</param>
/// <param name="Link">The link that matched, for link rules.</param>
public sealed record RuleReason(RuleReasonKind Kind, string Detail, string? Link = null)
{
    private const string EridInTextPrefix = "erid in text: ";
    private const string EridInLinkPrefix = "erid in link: ";
    private const string PhrasePrefix = "phrase: ";
    private const string LinkPrefix = "link: ";
    private const string ReplyPrefix = "reply ";
    private const string ReplySuffix = " has erid";

    /// <summary>The stored form.</summary>
    public override string ToString() => Kind switch
    {
        RuleReasonKind.EridInText => EridInTextPrefix + Detail,
        RuleReasonKind.EridInLink => EridInLinkPrefix + Detail,
        RuleReasonKind.Phrase => PhrasePrefix + Detail,
        RuleReasonKind.Link => $"{LinkPrefix}{Detail} ({Link})",
        RuleReasonKind.ReplyHasErid => ReplyPrefix + Detail + ReplySuffix,
        _ => Detail,
    };

    /// <summary>Reads a stored reason; an unknown text becomes <see cref="RuleReasonKind.Other"/>.</summary>
    public static RuleReason Parse(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (reason.StartsWith(EridInTextPrefix, StringComparison.Ordinal))
            return new RuleReason(RuleReasonKind.EridInText, reason[EridInTextPrefix.Length..]);
        if (reason.StartsWith(EridInLinkPrefix, StringComparison.Ordinal))
            return new RuleReason(RuleReasonKind.EridInLink, reason[EridInLinkPrefix.Length..]);
        if (reason.StartsWith(PhrasePrefix, StringComparison.Ordinal))
            return new RuleReason(RuleReasonKind.Phrase, reason[PhrasePrefix.Length..]);
        if (reason.StartsWith(LinkPrefix, StringComparison.Ordinal))
        {
            // "link: <pattern> (<address>)"; the pattern itself may contain " (".
            var rest = reason[LinkPrefix.Length..];
            var open = rest.LastIndexOf(" (", StringComparison.Ordinal);
            return open > 0 && rest.EndsWith(')')
                ? new RuleReason(RuleReasonKind.Link, rest[..open], rest[(open + 2)..^1])
                : new RuleReason(RuleReasonKind.Link, rest);
        }

        if (reason.StartsWith(ReplyPrefix, StringComparison.Ordinal) && reason.EndsWith(ReplySuffix, StringComparison.Ordinal)
            && reason.Length > ReplyPrefix.Length + ReplySuffix.Length)
            return new RuleReason(RuleReasonKind.ReplyHasErid, reason[ReplyPrefix.Length..^ReplySuffix.Length]);

        return new RuleReason(RuleReasonKind.Other, reason);
    }
}
