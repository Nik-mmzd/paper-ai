using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Tests.Pipeline;

public class DuplicateDetectorTests
{
    private static AnalyzedStory S(StoredItem item, int importance = 3, string source = "src") =>
        new(ThreadAssembler.Build([item], [], 0)[0], new Analysis(Verdicts.Keep, "Tech", item.Title ?? "t", "s", importance), source);

    [Fact]
    public void Same_article_address_ignoring_tracking_and_www()
    {
        var a = S(Make.Item(1, "Первый текст", url: "https://www.example.com/news/1?utm_source=rss"));
        var b = S(Make.Item(2, "Совсем другой текст", url: "http://example.com/news/1/", sourceId: 2));

        var group = Assert.Single(DuplicateDetector.Group([a, b]));

        Assert.Single(group.Repeats);
    }

    [Fact]
    public void Post_linking_to_another_story_article()
    {
        var article = S(Make.Item(1, "Полная статья о релизе", url: "https://opennet.example/art?num=42"));
        var post = S(Make.Item(2, "Вышел релиз, подробности", url: "https://t.me/chan/10",
            links: ["https://opennet.example/art?num=42"], sourceId: 2));

        Assert.Single(DuplicateDetector.Group([article, post]));
    }

    [Fact]
    public void Same_telegram_message_forwarded()
    {
        var a = S(Make.Item(1, "Пересылка: важное", links: ["https://t.me/origin/555"]));
        var b = S(Make.Item(2, "Тоже пересылка с комментарием", links: ["https://t.me/origin/555", "https://a.example/x", "https://b.example/y", "https://c.example/z"], sourceId: 2));

        Assert.Single(DuplicateDetector.Group([a, b]));
    }

    [Fact]
    public void Nearly_identical_text()
    {
        const string text = "Компания объявила о выпуске новой версии операционной системы с поддержкой новых процессоров и улучшенной безопасностью ядра";
        var a = S(Make.Item(1, text));
        var b = S(Make.Item(2, text + "!", sourceId: 2));
        var c = S(Make.Item(3, "Совершенно другая новость про погоду в Москве и прогноз на выходные с осадками и ветром", sourceId: 3));

        var groups = DuplicateDetector.Group([a, b, c]);

        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void Link_repeated_in_many_posts_of_a_source_is_boilerplate()
    {
        var footer = "https://example.com/subscribe-to-us";
        var items = Enumerable.Range(1, 3)
            .Select(i => S(Make.Item(i, $"Новость номер {i} о разных событиях, совсем не похожих друг на друга {i * 17}", links: [footer])))
            .ToList();

        Assert.Equal(3, DuplicateDetector.Group(items).Count);
    }

    [Fact]
    public void Channel_roots_and_invites_are_not_evidence()
    {
        var a = S(Make.Item(1, "Первая новость о технологиях", links: ["https://t.me/somechannel", "https://t.me/+invite"]));
        var b = S(Make.Item(2, "Вторая новость о политике", links: ["https://t.me/somechannel", "https://t.me/+invite"], sourceId: 2));

        Assert.Equal(2, DuplicateDetector.Group([a, b]).Count);
    }

    [Fact]
    public void Main_story_is_the_most_important()
    {
        var a = S(Make.Item(1, "x", url: "https://e.example/a"), importance: 2);
        var b = S(Make.Item(2, "y", url: "https://e.example/a", sourceId: 2), importance: 5);

        var group = Assert.Single(DuplicateDetector.Group([a, b]));

        Assert.Same(b, group.Main);
    }

    [Theory]
    [InlineData("https://www.Example.com/a/b/?utm_medium=x&id=5#frag", "example.com/a/b?id=5")]
    [InlineData("https://telegram.me/chan/12", "t.me/chan/12")]
    [InlineData("ftp://example.com/file", null)]
    [InlineData("not a url", null)]
    public void Url_normalization(string url, string? expected) =>
        Assert.Equal(expected, DuplicateDetector.NormalizeUrl(url));
}
