using PaperAi.Core.Issues;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Text;

namespace PaperAi.Core.Tests.Issues;

public class IssueLanguageTests
{
    [Theory]
    [InlineData("uk", "uk")]
    [InlineData(" UK ", "uk")]
    [InlineData("ua", "uk")]
    [InlineData("Українська", "uk")]
    [InlineData("ukrainian", "uk")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("", "en")]
    [InlineData("Klingon", "Klingon")]
    public void Normalizes_codes_and_names(string input, string expected) =>
        Assert.Equal(expected, IssueLanguages.Normalize(input));

    [Fact]
    public void Display_name_is_native_and_capitalized()
    {
        Assert.Equal("Українська", IssueLanguages.DisplayName("uk"));
        Assert.Equal("Klingon", IssueLanguages.DisplayName("Klingon"));
    }

    [Fact]
    public void Prompt_names_the_language_in_english_or_passes_it_through()
    {
        Assert.Equal("Ukrainian", Prompts.LanguageName("uk"));
        Assert.Equal("Klingon", Prompts.LanguageName("Klingon"));
    }

    [Fact]
    public void Ukrainian_issue_labels_and_dates()
    {
        var labels = IssueLabels.For("uk", TimeZoneInfo.Utc);
        var date = new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);

        Assert.Equal("uk", labels.Language);
        Assert.Equal("Головне", labels.Lead);
        Assert.Equal("Головний редактор", labels.Editor);
        Assert.Equal("3 грудня 2026", labels.FormatDate(date));
        Assert.Equal("09:30", labels.FormatTime(date));
        Assert.StartsWith("Випуск №", labels.FormatIssueNumber(7), StringComparison.Ordinal);
    }

    [Fact]
    public void Other_languages_fall_back_to_english_labels() =>
        Assert.Equal("Top story", IssueLabels.For("de", TimeZoneInfo.Utc).Lead);

    [Fact]
    public void Ukrainian_defaults_exist()
    {
        Assert.Contains("Політика", DefaultContent.Rubrics("uk"));
        Assert.Contains("Відсіюй", DefaultContent.EditorialInstructions("uk"), StringComparison.Ordinal);
        Assert.Contains("Politics", DefaultContent.Rubrics("de"));
    }

    [Theory]
    [InlineData("перенесення", "пе-ре-не-сен-ня")]
    [InlineData("інформація", "ін-фор-ма-ція")]
    [InlineData("ґрунтовний", "ґрун-тов-ний")]
    public void Ukrainian_words(string word, string expected) =>
        Assert.Equal(expected, SoftHyphenator.HyphenateUkrainianWord(word).Replace(SoftHyphenator.SoftHyphen, '-'));

    [Fact]
    public void Ukrainian_text_is_hyphenated_but_apostrophes_are_left_alone()
    {
        var result = SoftHyphenator.Hyphenate("Міністерство повідомило: м'ясо подорожчало.", "uk");

        Assert.Contains(SoftHyphenator.SoftHyphen, result);
        Assert.Contains("м'ясо", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_store_normalizes_the_language()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """{ "model": { "issueLanguage": "Українська" } }""");

        var e = new JsonSettingsStore(path, Microsoft.Extensions.Logging.Abstractions.NullLogger<JsonSettingsStore>.Instance).Get().Editions[0];

        Assert.Equal("uk", e.Content.IssueLanguage);
        Assert.Contains("Політика", e.Content.Rubrics);
    }
}
