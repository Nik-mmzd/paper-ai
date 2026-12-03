using PaperAi.Core.Pipeline;
using PaperAi.Core.Rules;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Tests.Pipeline;

public class RuleEngineTests
{
    private static RuleEngine Engine(Action<FilterSettings>? configure = null)
    {
        var s = new FilterSettings { EridEnabled = true, TextPatterns = DefaultContent.AdTextPatterns.ToList() };
        configure?.Invoke(s);
        return new RuleEngine(s);
    }

    [Theory]
    [InlineData("Реклама. ООО «Ромашка», ИНН 7700000000, erid: 2VtzqvWgxEH")]
    [InlineData("Скидки до 50%! Erid 2SDnjeKmqQt")]
    [InlineData("ERID=LjN8KXo1z")]
    [InlineData("Партнёрский пост\n\nerid:Kra23XyQZ")]
    public void Erid_in_text_is_an_ad(string text)
    {
        var verdict = Engine().Evaluate(Make.Item(1, text));

        Assert.True(verdict.IsAd);
        Assert.StartsWith("erid in text", verdict.Reason);
    }

    [Theory]
    [InlineData("Как устроена маркировка erid в российской рекламе")]
    [InlineData("The erid system explained")]
    [InlineData("Сотрудник Merida рассказал о работе")]
    public void Mentions_of_erid_are_not_ads(string text) =>
        Assert.False(Engine().Evaluate(Make.Item(1, text)).IsAd);

    [Fact]
    public void Erid_in_hidden_link_is_an_ad()
    {
        var item = Make.Item(1, "Отличный сервис, всем советую", links: ["https://example.com/promo?utm_source=tg&erid=2VtzqwAbCdE"]);

        var verdict = Engine().Evaluate(item);

        Assert.True(verdict.IsAd);
        Assert.StartsWith("erid in link", verdict.Reason);
    }

    [Fact]
    public void Url_encoded_erid_in_link_is_found()
    {
        var item = Make.Item(1, "text", links: ["https://ad.example/redirect?to=https%3A%2F%2Fshop.example%2F%3Ferid%3D2VtzqwAbCdE"]);

        Assert.True(Engine().Evaluate(item).IsAd);
    }

    [Fact]
    public void Erid_check_can_be_switched_off()
    {
        var verdict = Engine(s => s.EridEnabled = false).Evaluate(Make.Item(1, "erid: 2VtzqvWgxEH"));

        Assert.False(verdict.IsAd);
    }

    [Fact]
    public void Reply_with_erid_marks_the_post_it_answers()
    {
        var parent = Make.Item(1, "Мы запустили новый продукт");
        var reply = Make.Item(2, "Подробнее по ссылке, erid: 2VtzqvWgxEH", replyTo: "1");
        var stories = ThreadAssembler.Build([parent, reply], [], 3);

        var verdicts = Engine().Evaluate(stories);

        Assert.True(verdicts[2].IsAd);
        Assert.True(verdicts[1].IsAd);
        Assert.Equal("reply 2 has erid", verdicts[1].Reason);
    }

    [Fact]
    public void Reply_with_ad_phrase_does_not_mark_the_parent()
    {
        var parent = Make.Item(1, "Новость дня");
        var reply = Make.Item(2, "#реклама купите слона", replyTo: "1");

        var verdicts = Engine().Evaluate(ThreadAssembler.Build([parent, reply], [], 3));

        Assert.True(verdicts[2].IsAd);
        Assert.False(verdicts[1].IsAd);
    }

    [Theory]
    [InlineData("Пост #реклама", true)]
    [InlineData("#Реклама. Магазин", true)]
    [InlineData("Опубликовано на правах рекламы", true)]
    [InlineData("Это #рекламация, а не реклама", false)]
    [InlineData("New #admin tools released", false)]
    [InlineData("Sponsored by #ad partners", true)]
    public void Phrases_match_whole_words(string text, bool isAd) =>
        Assert.Equal(isAd, Engine().Evaluate(Make.Item(1, text)).IsAd);

    [Fact]
    public void Regex_pattern_in_slashes()
    {
        var engine = Engine(s => s.TextPatterns = ["/промокод\\w*/"]);

        Assert.True(engine.Evaluate(Make.Item(1, "Скидка по промокоду SALE")).IsAd);
        Assert.Equal("phrase: /промокод\\w*/", engine.Evaluate(Make.Item(1, "Скидка по промокоду SALE")).Reason);
    }

    [Fact]
    public void Invalid_regex_is_reported_and_ignored()
    {
        var engine = Engine(s => s.TextPatterns = ["/([unclosed/"]);

        Assert.Single(engine.Errors);
        Assert.Equal(["/([unclosed/"], engine.InvalidPatterns);
        Assert.False(engine.Evaluate(Make.Item(1, "([unclosed")).IsAd);
    }

    [Fact]
    public void Link_patterns_apply_to_links_in_the_post_but_not_to_its_own_address()
    {
        var engine = Engine(s => s.LinkPatterns = ["t.me/+"]);

        Assert.True(engine.Evaluate(Make.Item(1, "Вступайте", links: ["https://t.me/+AbCdEf"])).IsAd);
        Assert.False(engine.Evaluate(Make.Item(1, "Новость", url: "https://t.me/+AbCdEf")).IsAd);
    }
}
