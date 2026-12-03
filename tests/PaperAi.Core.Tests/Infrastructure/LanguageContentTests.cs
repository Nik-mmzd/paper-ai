using PaperAi.Core.Settings;

namespace PaperAi.Core.Tests.Infrastructure;

public class LanguageContentTests
{
    [Fact]
    public void Defaults_of_earlier_versions_count_as_untouched_when_the_language_changes()
    {
        var edition = AppSettings.CreateDefault(new System.Globalization.CultureInfo("ru-RU")).Editions[0];
        edition.Content.EditorialInstructions = """
            Интересны значимые события: политика, экономика, технологии, наука, общество.
            Отсеивай рекламу, розыгрыши, опросы, мемы и посты без новостного содержания.
            Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
            """;
        edition.Issue.PublicationNames = ["Первый кAIнал", "AI Times"];

        DefaultContent.SwitchIssueLanguage(edition, "uk");

        Assert.Equal(DefaultContent.Rubrics("uk"), edition.Content.Rubrics);
        Assert.Equal(DefaultContent.EditorialInstructions("uk"), edition.Content.EditorialInstructions);
        Assert.Equal(DefaultContent.PublicationNames("uk"), edition.Issue.PublicationNames);
    }

    [Fact]
    public void Edited_parts_stay_and_are_reported_as_not_the_defaults_of_the_new_language()
    {
        var content = new LanguageContent(["Мир", "Разное"], DefaultContent.EditorialInstructions("ru"), ["Моя газета"]);

        var switched = content.SwitchLanguage("ru", "en");

        Assert.Equal(["Мир", "Разное"], switched.Rubrics);
        Assert.Equal(DefaultContent.EditorialInstructions("en"), switched.Instructions);
        Assert.Equal(["Моя газета"], switched.PublicationNames);
        Assert.Equal(LanguageParts.Rubrics | LanguageParts.PublicationNames, switched.NotDefaultFor("en"));
        Assert.Equal(LanguageParts.None, switched.WithDefaults(switched.NotDefaultFor("en"), "en").NotDefaultFor("en"));
    }

    [Fact]
    public void Instructions_of_an_earlier_version_are_not_the_current_defaults()
    {
        var earlier = """
            Cover significant news on any subject: what is worth knowing about the past day.
            Drop ads, giveaways, polls, memes, greetings, announcements of the channel itself and posts without news value.
            Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
            """;
        var content = new LanguageContent(DefaultContent.Rubrics("en"), earlier, DefaultContent.PublicationNames("en"));

        Assert.True(DefaultContent.WereDefaultInstructions(earlier, "en"));
        Assert.Equal(LanguageParts.Rubrics | LanguageParts.Instructions | LanguageParts.PublicationNames, content.StillDefaultFor("en"));
        Assert.Equal(LanguageParts.Instructions, content.NotDefaultFor("en"));
        Assert.DoesNotContain("past day", DefaultContent.EditorialInstructions("en"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ru", true)]
    [InlineData("uk", true)]
    [InlineData("en", true)]
    [InlineData("de", false)]
    public void Only_some_languages_have_defaults_of_their_own(string language, bool own) =>
        Assert.Equal(own, DefaultContent.HasOwnDefaults(language));
}
