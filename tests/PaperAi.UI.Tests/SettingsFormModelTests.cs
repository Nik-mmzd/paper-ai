using PaperAi.Plugins;
using PaperAi.UI.Forms;

namespace PaperAi.UI.Tests;

public class SettingsFormModelTests
{
    private static readonly SettingsSchema Schema = new(
    [
        new SettingField("url", SettingKind.Url, "Address") { Required = true },
        new SettingField("mode", SettingKind.Choice, "Mode")
        {
            DefaultValue = "auto",
            Choices = [new SettingChoice("auto", "Auto"), new SettingChoice("never", "Never")],
        },
        new SettingField("count", SettingKind.Integer, "Count"),
        new SettingField("flag", SettingKind.Boolean, "Flag"),
        new SettingField("notes", SettingKind.Multiline, "Notes"),
        new SettingField("token", SettingKind.Secret, "Token") { Required = true },
    ]);

    [Fact]
    public void Missing_values_get_defaults()
    {
        var form = new SettingsFormModel(Schema);

        Assert.Equal("auto", form.Get("mode"));
        Assert.Equal("false", form.Get("flag"));
        Assert.Null(form.Get("url"));
        Assert.Null(form.Get("token"));
    }

    [Fact]
    public void Stored_values_win_over_defaults()
    {
        var form = new SettingsFormModel(Schema, new Dictionary<string, string?> { ["mode"] = "never", ["flag"] = "true" });

        Assert.Equal("never", form.Get("mode"));
        Assert.Equal("true", form.Get("flag"));
    }

    [Fact]
    public void Required_fields_and_formats_are_checked()
    {
        var form = new SettingsFormModel(Schema);
        form.Set("count", "twelve");
        form.Set("mode", "sometimes");

        Assert.False(form.Validate());
        Assert.Equal(FieldError.Required, form.Errors["url"]);
        Assert.Equal(FieldError.Required, form.Errors["token"]);
        Assert.Equal(FieldError.InvalidInteger, form.Errors["count"]);
        Assert.Equal(FieldError.InvalidChoice, form.Errors["mode"]);
        Assert.False(form.Errors.ContainsKey("notes"));
    }

    [Fact]
    public void Bare_addresses_get_https_and_bad_ones_are_rejected()
    {
        var form = new SettingsFormModel(Schema, storedSecrets: ["token"]);

        form.Set("url", "example.com/feed");
        Assert.True(form.Validate());
        Assert.Equal("https://example.com/feed", form.Get("url"));

        form.Set("url", "not an address");
        Assert.False(form.Validate());
        Assert.Equal(FieldError.InvalidUrl, form.Errors["url"]);
    }

    [Theory]
    [InlineData("https://lenta.ru/rss", "https://lenta.ru/rss")]
    [InlineData("http://localhost:1200/telegram/channel/x", "http://localhost:1200/telegram/channel/x")]
    [InlineData("habr.com", "https://habr.com")]
    [InlineData("ftp://example.com/feed", null)]
    [InlineData("word", null)]
    [InlineData("", null)]
    public void Url_normalization(string input, string? expected) => Assert.Equal(expected, SettingsFormModel.NormalizeUrl(input));

    [Fact]
    public void Secrets_are_kept_apart_from_values()
    {
        var form = new SettingsFormModel(Schema, new Dictionary<string, string?> { ["url"] = "https://a.example/rss" }, ["token"]);

        Assert.True(form.HasStoredSecret("token"));
        Assert.True(form.Validate());
        Assert.False(form.ToValues().ContainsKey("token"));
        Assert.Empty(form.SecretChanges());

        form.SetNewSecret("token", "s3cret");
        Assert.Equal("s3cret", form.SecretChanges()["token"]);

        form.RemoveStoredSecret("token");
        Assert.False(form.HasStoredSecret("token"));
        Assert.Null(form.SecretChanges()["token"]);
        Assert.False(form.Validate());
        Assert.Equal(FieldError.Required, form.Errors["token"]);
    }

    [Fact]
    public void Candidate_settings_fill_the_form_and_blank_values_are_not_stored()
    {
        var form = new SettingsFormModel(Schema);
        form.Apply(new SettingsValues([new KeyValuePair<string, string?>("url", "https://a.example/feed")]));

        var values = form.ToValues();
        Assert.Equal("https://a.example/feed", values.Get("url"));
        Assert.Equal("auto", values.Get("mode"));
        Assert.Null(values.Get("notes"));
    }
}
