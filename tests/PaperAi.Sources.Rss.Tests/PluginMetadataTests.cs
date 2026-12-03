using System.Globalization;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss.Tests;

public class PluginMetadataTests
{
    private static readonly CultureInfo Russian = new("ru-RU");
    private static readonly CultureInfo English = new("en-US");

    [Fact]
    public void Describes_itself()
    {
        var plugin = new RssSourcePlugin();

        Assert.Equal("rss", plugin.Info.Id);
        Assert.Equal("1.0", plugin.Info.Version);
        Assert.Equal("RSS and Atom feeds", plugin.Info.Name.Get(English));
        Assert.Equal("Ленты RSS и Atom", plugin.Info.Name.Get(Russian));
        Assert.Empty(plugin.PluginSettings.Fields);
    }

    [Fact]
    public void Source_settings_have_address_full_text_mode_and_exclusions()
    {
        var fields = new RssSourcePlugin().SourceSettings.Fields;

        Assert.Equal(["url", "fullText", "fullTextExclude"], fields.Select(f => f.Key));

        var url = fields[0];
        Assert.Equal(SettingKind.Url, url.Kind);
        Assert.True(url.Required);
        Assert.Equal("Адрес ленты", url.Label.Get(Russian));

        var fullText = fields[1];
        Assert.Equal(SettingKind.Choice, fullText.Kind);
        Assert.Equal("auto", fullText.DefaultValue);
        Assert.Equal("Скачивать полные статьи", fullText.Label.Get(Russian));
        Assert.NotNull(fullText.Help);
        Assert.NotEqual(fullText.Help.Get(English), fullText.Help.Get(Russian));
        Assert.Equal(["auto", "always", "never"], fullText.Choices.Select(c => c.Value));
        Assert.Equal(["Automatically", "Always", "Never"], fullText.Choices.Select(c => c.Label.Get(English)));
        Assert.Equal(["Автоматически", "Всегда", "Никогда"], fullText.Choices.Select(c => c.Label.Get(Russian)));
    }

    [Fact]
    public async Task Needs_no_authorization()
    {
        var plugin = new RssSourcePlugin();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(AuthStatus.NotRequired, (await plugin.GetAuthStateAsync(ct)).Status);
        Assert.Equal(AuthStepKind.Done, (await plugin.ContinueAuthAsync(null, ct)).Kind);
    }
}
