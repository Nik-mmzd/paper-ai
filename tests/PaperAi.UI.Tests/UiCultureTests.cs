namespace PaperAi.UI.Tests;

public class UiCultureTests
{
    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    [InlineData(" RU ")]
    public void Supported_languages_are_applied(string language)
    {
        var (ui, culture) = UiCulture.Resolve(language);

        Assert.Equal(language.Trim().ToLowerInvariant(), ui.TwoLetterISOLanguageName);
        Assert.Equal(language.Trim().ToLowerInvariant(), culture.TwoLetterISOLanguageName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("de")]
    public void Empty_or_unknown_means_the_system_language(string? language) =>
        Assert.Equal(UiCulture.Resolve(""), UiCulture.Resolve(language));
}
