using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using PaperAi.Core.Pipeline;
using PaperAi.UI.Forms;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Tests;

/// <summary>Interface strings exist in English and Russian, and every key used in code is defined.</summary>
public partial class ResourceTests
{
    private static readonly string UiSource = Path.Combine(FindRepositoryRoot(), "src", "PaperAi.UI");

    [Fact]
    public void English_and_russian_have_the_same_keys_and_no_empty_values()
    {
        var en = Load("Strings.resx");
        var ru = Load("Strings.ru.resx");

        Assert.Empty(en.Keys.Except(ru.Keys));
        Assert.Empty(ru.Keys.Except(en.Keys));
        Assert.DoesNotContain(en, kv => string.IsNullOrWhiteSpace(kv.Value));
        Assert.DoesNotContain(ru, kv => string.IsNullOrWhiteSpace(kv.Value));
    }

    [Fact]
    public void Translations_keep_the_format_placeholders()
    {
        var en = Load("Strings.resx");
        var ru = Load("Strings.ru.resx");

        foreach (var (key, value) in en)
            Assert.True(Placeholders(value).SetEquals(Placeholders(ru[key])), $"Placeholders differ for {key}");
    }

    [Fact]
    public void Every_key_used_in_code_is_defined()
    {
        var defined = Load("Strings.resx").Keys.ToHashSet(StringComparer.Ordinal);
        // The hosts use the interface strings too: tray menu and notifications, messages in the terminal.
        var appSource = Path.Combine(FindRepositoryRoot(), "src", "PaperAi.App");
        var webSource = Path.Combine(FindRepositoryRoot(), "src", "PaperAi.Web");
        var used = new[] { UiSource, appSource, webSource }.SelectMany(dir => Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => LiteralKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(used);
        Assert.Empty(used.Except(defined));
    }

    [Fact]
    public void Keys_built_from_enums_are_defined()
    {
        var defined = Load("Strings.resx").Keys.ToHashSet(StringComparer.Ordinal);

        foreach (var stage in Enum.GetValues<RunStage>())
            Assert.Contains($"RunStage_{stage}", defined);
        foreach (var error in Enum.GetValues<FieldError>())
            Assert.Contains($"FieldError_{error}", defined);
        Assert.Contains("Output_pdf", defined);
        Assert.Contains("Output_markdown", defined);
        Assert.Contains("Output_print", defined);
        foreach (var origin in Enum.GetValues<PaperAi.Core.Sources.PluginOrigin>())
            Assert.Contains($"PluginsPage_Origin{origin}", defined);
    }

    [Fact]
    public async Task Localizer_follows_the_language_in_settings()
    {
        var settings = FakeSettingsStore.WithLanguage("ru");
        var localizer = Ui.Services(settings).GetRequiredService<IStringLocalizer<Strings>>();

        Assert.Equal("Выпуски", localizer["Nav_Issues"].Value);
        Assert.Equal("№ 7", localizer["Issue_Number", 7].Value);

        var changed = settings.Get();
        changed.General.UiLanguage = "en";
        await settings.SaveAsync(changed, CancellationToken.None);

        Assert.Equal("Issues", localizer["Nav_Issues"].Value);
        Assert.Equal("No. 7", localizer["Issue_Number", 7].Value);
        Assert.True(localizer["No_such_key"].ResourceNotFound);
        Assert.Contains(localizer.GetAllStrings(true), s => s.Name == "Nav_Issues" && s.Value == "Issues");
    }

    private static Dictionary<string, string> Load(string fileName) =>
        XDocument.Load(Path.Combine(UiSource, "Resources", fileName))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "", StringComparer.Ordinal);

    private static HashSet<string> Placeholders(string value) =>
        FormatPlaceholder().Matches(value).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PaperAi.slnx")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("The repository root (PaperAi.slnx) was not found above the test output folder.");
    }

    // L["Key"], l["Key"], _l["Key"] and L["Key", args] with a literal key.
    [GeneratedRegex("""\b_?[lL]\["([A-Za-z0-9_]+)"[\],]""")]
    private static partial Regex LiteralKey();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex FormatPlaceholder();
}
