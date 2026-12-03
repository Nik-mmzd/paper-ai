namespace PaperAi.Sources.Rss.Tests;

public class FullTextHeuristicTests
{
    private const string Url = "https://news.example.com/a";

    private const string Preview =
        "Опубликован выпуск свободного файлового менеджера, развиваемого сообществом добровольцев. "
        + "В новой версии появилась поддержка вкладок.";

    [Fact]
    public void Without_url_there_is_nothing_to_download()
    {
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Always, null, "Headline", "Short"));
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, null, "Headline", "Short..."));
    }

    [Fact]
    public void Always_and_never_override_the_heuristic()
    {
        Assert.True(FullTextHeuristic.NeedsFullText(FullTextMode.Always, Url, "T", new string('x', 5000)));
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Never, Url, "Headline", "Read more"));
    }

    [Fact]
    public void Distinct_headline_over_short_text_is_a_preview()
    {
        Assert.True(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, "Выпуск файлового менеджера Звезда 3.0", Preview));
    }

    [Fact]
    public void Long_text_is_complete()
    {
        var text = string.Join(' ', Enumerable.Repeat("Длинный текст статьи.", 200));

        Assert.True(text.Length >= FullTextHeuristic.CompleteTextLength);
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, "Headline", text + "..."));
    }

    [Theory]
    [InlineData("The story begins here…")]
    [InlineData("The story begins here...")]
    [InlineData("The story begins here [...]")]
    [InlineData("The story begins here [&#8230;]")]
    [InlineData("The story begins here. Read more »")]
    [InlineData("The story begins here. READ MORE")]
    [InlineData("The story begins here. Continue reading →")]
    [InlineData("История начинается здесь. Читать далее")]
    [InlineData("История начинается здесь. Подробнее...")]
    [InlineData("История начинается здесь. подробнее:")]
    public void Truncated_text_is_a_preview_even_when_title_matches(string text)
    {
        var decoded = System.Net.WebUtility.HtmlDecode(text);

        Assert.True(FullTextHeuristic.EndsWithTruncationMarker(decoded));
        Assert.True(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, decoded[..10], decoded));
    }

    [Theory]
    [InlineData("We spread more")]
    [InlineData("The end.")]
    [InlineData("Подробнее по ссылке")]
    public void Ordinary_endings_are_not_truncation(string text)
    {
        Assert.False(FullTextHeuristic.EndsWithTruncationMarker(text));
    }

    [Theory]
    [InlineData("🖼 Городской совет утвердил новый маршрут трамвая")]
    [InlineData("⚡️Синоптики обещают сильный снегопад — высота сугробов достигнет 20 сант...")]
    [InlineData("Городской совет утвердил: новый маршрут")]
    public void Title_made_from_the_start_of_the_text_means_a_complete_post(string title)
    {
        const string text = "Городской совет утвердил новый маршрут трамвая\n\nСиноптики обещают сильный снегопад — высота сугробов достигнет 20 сантиметров";
        var adjusted = title.Contains("Синоптики", StringComparison.Ordinal) ? text[(text.IndexOf('\n') + 2)..] : text;

        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, title, adjusted));
    }

    [Fact]
    public void Reply_title_matches_the_text_after_the_quote()
    {
        const string text = "Городские новости:\n\nРемонт моста продлится дольше\n\nМэрия ответила на вопросы жителей о ремонте моста";
        const string withoutQuotes = "Мэрия ответила на вопросы жителей о ремонте моста";

        Assert.True(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, "↩️ ❗️ Мэрия ответила на вопросы жителей о ре...", text));
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, "↩️ ❗️ Мэрия ответила на вопросы жителей о ре...", text, withoutQuotes));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("🖼")]
    public void Missing_title_means_a_complete_post(string? title)
    {
        Assert.False(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, title, Preview));
    }

    [Fact]
    public void Title_mentioned_later_in_a_teaser_is_still_a_preview()
    {
        const string text = "A short teaser of the article.\n\nThe post Big News Today appeared first on Example Site.";

        Assert.True(FullTextHeuristic.NeedsFullText(FullTextMode.Auto, Url, "Big News Today", text));
    }

    [Theory]
    [InlineData(null, "Auto")]
    [InlineData("auto", "Auto")]
    [InlineData("ALWAYS", "Always")]
    [InlineData(" never ", "Never")]
    [InlineData("bogus", "Auto")]
    public void Parses_mode(string? value, string expected)
    {
        Assert.Equal(expected, FullTextHeuristic.ParseMode(value).ToString());
    }

    [Fact]
    public void Normalization_keeps_letters_and_digits_only()
    {
        Assert.Equal("15 18 сант", FullTextHeuristic.Normalize("⚡️ 15-18 САНТ..."));
    }
}
