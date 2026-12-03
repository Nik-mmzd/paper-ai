using PaperAi.Core.Rules;

namespace PaperAi.Core.Tests.Filters;

public class RuleReasonTests
{
    public static TheoryData<RuleReason> Reasons => new()
    {
        new RuleReason(RuleReasonKind.EridInText, "2VtzqvWgxEH"),
        new RuleReason(RuleReasonKind.EridInLink, "https://ads.example/?erid=abc12"),
        new RuleReason(RuleReasonKind.Phrase, "/promo (code)?/"),
        new RuleReason(RuleReasonKind.Link, "ads (beta)", "https://ads.example/x"),
        new RuleReason(RuleReasonKind.ReplyHasErid, "123"),
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Stored_form_parses_back(RuleReason reason) =>
        Assert.Equal(reason, RuleReason.Parse(reason.ToString()));

    [Fact]
    public void Reads_reasons_stored_by_earlier_versions()
    {
        Assert.Equal(new RuleReason(RuleReasonKind.Link, "utm_source=ads", "https://x.example/?utm_source=ads"),
            RuleReason.Parse("link: utm_source=ads (https://x.example/?utm_source=ads)"));
        Assert.Equal(new RuleReason(RuleReasonKind.ReplyHasErid, "77"), RuleReason.Parse("reply 77 has erid"));
    }

    [Fact]
    public void Unknown_text_is_kept_as_is() =>
        Assert.Equal(new RuleReason(RuleReasonKind.Other, "something new"), RuleReason.Parse("something new"));
}
