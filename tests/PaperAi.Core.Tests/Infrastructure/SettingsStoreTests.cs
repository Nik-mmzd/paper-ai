using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Tests.Infrastructure;

public class SettingsStoreTests
{
    [Fact]
    public void Creates_defaults_from_plan_when_file_is_missing()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");

        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("ru-RU"));
        var s = store.Get();

        Assert.True(File.Exists(path));
        Assert.Equal(24, s.Collection.LookbackHours);
        Assert.Equal(30, s.General.CacheTtlDays);
        Assert.Equal(3, s.Collection.ThreadDepth);
        Assert.Equal(100, s.Collection.MaxItemsPerSource);
        Assert.Equal(500, s.Collection.MaxItemsPerRun);
        Assert.Equal(6000, s.Collection.MaxTextChars);
        Assert.Empty(s.Model.Presets);
        Assert.False(s.Model.IsModelSetUp);
        Assert.Equal(3, s.Collection.DedupMemoryDays);
        Assert.True(s.Output.PdfEnabled);
        Assert.Equal("newspaper", s.Issue.Template);
        Assert.Equal("A4", s.Issue.PaperSize);
        Assert.Equal("ru", s.Model.IssueLanguage);
        Assert.Contains("Технологии", s.Model.Rubrics);
        Assert.True(s.Filters.EridEnabled);
        Assert.Equal(DefaultContent.PublicationNames("ru"), s.Issue.PublicationNames);
        Assert.Contains("Алгоритмы и факты", s.Issue.PublicationNames);
        Assert.Equal(PublicationNameMode.EachIssue, s.Issue.PublicationNameMode);
    }

    [Fact]
    public async Task New_settings_ask_for_the_wizard_and_remember_it_was_done()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("ru-RU"));
        Assert.False(store.Get().General.SetupDone);

        var s = store.Get();
        s.General.SetupDone = true;
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        Assert.True(new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get().General.SetupDone);
    }

    [Fact]
    public void Settings_from_before_the_wizard_count_as_set_up()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """{ "schemaVersion": 1, "general": { "uiLanguage": "ru", "cacheTtlDays": 30 } }""");

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();
        Assert.True(s.General.SetupDone);
        Assert.True(s.General.CloseToTray);
    }

    [Fact]
    public void Switching_the_issue_language_replaces_only_untouched_defaults()
    {
        var s = AppSettings.CreateDefault(new CultureInfo("ru-RU"));
        s.Model.Rubrics = ["Своя рубрика", "Разное"];

        DefaultContent.SwitchIssueLanguage(s, "English");

        Assert.Equal("en", s.Model.IssueLanguage);
        Assert.Equal(["Своя рубрика", "Разное"], s.Model.Rubrics);
        Assert.Equal(DefaultContent.EditorialInstructions("en"), s.Model.EditorialInstructions);
        Assert.Equal(DefaultContent.PublicationNames("en"), s.Issue.PublicationNames);
    }

    [Fact]
    public async Task A_name_picked_once_stays_and_is_replaced_only_when_removed_from_the_list()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("ru-RU"));
        var s = store.Get();
        s.Issue.PublicationNameMode = PublicationNameMode.Fixed;
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var chosen = store.Get().Issue.FixedPublicationName;
        Assert.Contains(chosen, s.Issue.PublicationNames);
        Assert.Equal(chosen, new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get().Issue.FixedPublicationName);
        Assert.All(Enumerable.Range(0, 20), _ => Assert.Equal(chosen, store.Get().Issue.PickPublicationName(Random.Shared)));

        s = store.Get();
        s.Issue.PublicationNames = ["Только это"];
        await store.SaveAsync(s, TestContext.Current.CancellationToken);
        Assert.Equal("Только это", store.Get().Issue.FixedPublicationName);
    }

    [Fact]
    public void Each_issue_mode_picks_from_the_whole_list()
    {
        var issue = new IssueSettings { PublicationNames = ["A", "B", "C"], FixedPublicationName = "A" };

        var picked = Enumerable.Range(0, 200).Select(i => issue.PickPublicationName(new Random(i))).ToHashSet();

        Assert.Equal(["A", "B", "C"], picked.Order());
    }

    [Fact]
    public void English_system_gets_english_defaults()
    {
        using var temp = new TempDirectory();

        var store = new JsonSettingsStore(temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance, new CultureInfo("de-DE"));

        Assert.Equal("en", store.Get().Model.IssueLanguage);
        Assert.Contains("Technology", store.Get().Model.Rubrics);
    }

    [Fact]
    public async Task Saved_settings_survive_reload()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, CultureInfo.InvariantCulture);

        var s = store.Get();
        s.Issue.PublicationNames = ["Утренний листок", "Вечерний листок"];
        s.Model.Presets.Add(new ModelPreset { Id = "p1", Name = "free", Model = "some/model:free", BaseUrl = "https://openrouter.ai/api/v1" });
        s.Filters.LinkPatterns.Add("ads.example.com");
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var reloaded = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();
        Assert.Equal(["Утренний листок", "Вечерний листок"], reloaded.Issue.PublicationNames);
        Assert.Equal("some/model:free", reloaded.Model.AnalysisPreset().Model);
        Assert.Equal("p1", reloaded.Model.AnalysisPresetId);
        Assert.Equal(["ads.example.com"], reloaded.Filters.LinkPatterns);
    }

    [Fact]
    public void Model_profiles_of_version_1_move_into_presets_and_keep_their_keys()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 1,
              "model": {
                "cheap": { "provider": "ollama", "baseUrl": "http://localhost:11434/v1", "model": "qwen3.5:4b" },
                "strong": { "provider": "anthropic", "baseUrl": "https://api.anthropic.com/v1", "model": "claude-haiku-5-5",
                            "promptPricePerMillion": 0.1 },
                "strongSameAsCheap": false,
                "maxParallelRequests": 2
              }
            }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        var analysis = s.Model.AnalysisPreset();
        var composition = s.Model.CompositionPreset();
        Assert.Equal(("cheap", "ollama-qwen3.5:4b", "qwen3.5:4b", 2), (analysis.Id, analysis.Name, analysis.Model, analysis.MaxParallelRequests));
        Assert.Equal(("strong", "claude-haiku-5-5", 0.1m), (composition.Id, composition.Model, composition.PromptPricePerMillion!.Value));
        Assert.Equal("model.cheap.apiKey", ModelSettings.ApiKeySecretName(analysis.Id));

        // The file is rewritten once, without the old fields.
        var json = File.ReadAllText(path);
        Assert.DoesNotContain("\"cheap\":", json, StringComparison.Ordinal);
        Assert.DoesNotContain("strongSameAsCheap", json, StringComparison.Ordinal);
        Assert.Contains("\"presets\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_strong_profile_that_was_not_used_stays_as_a_preset_without_a_role()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            { "model": { "cheap": { "provider": "ollama", "baseUrl": "http://localhost:11434/v1", "model": "qwen3.5:4b" },
                         "strong": { "provider": "openrouter", "model": "x/y" }, "strongSameAsCheap": true } }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.Equal(["cheap", "strong"], s.Model.Presets.Select(p => p.Id));
        Assert.Equal("", s.Model.CompositionPresetId);
        Assert.Equal("cheap", s.Model.CompositionPreset().Id);
    }

    [Fact]
    public void Profiles_that_were_never_set_up_do_not_become_presets()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            { "model": { "cheap": { "provider": "openrouter", "baseUrl": "https://openrouter.ai/api/v1", "model": "" },
                         "strong": { "provider": "openrouter", "baseUrl": "https://openrouter.ai/api/v1", "model": "" },
                         "strongSameAsCheap": true, "maxParallelRequests": 4 } }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.Empty(s.Model.Presets);
        Assert.Equal("", s.Model.AnalysisPresetId);
        Assert.False(s.Model.IsModelSetUp);
    }

    [Fact]
    public void Presets_are_repaired_and_the_default_ones_point_at_existing_presets()
    {
        var s = new AppSettings();
        s.Model.Presets =
        [
            new ModelPreset { Id = "a", Name = " ", Provider = "anthropic", Model = "claude-haiku-5-5", MaxParallelRequests = 0 },
            new ModelPreset { Id = "a", Name = "copy", Model = "m" },
        ];
        s.Model.AnalysisPresetId = "missing";
        s.Model.CompositionPresetId = "a";

        JsonSettingsStore.Normalize(s);

        Assert.Equal("anthropic-claude-haiku-5-5", s.Model.Presets[0].Name);
        Assert.Equal(1, s.Model.Presets[0].MaxParallelRequests);
        Assert.NotEqual("a", s.Model.Presets[1].Id);
        Assert.Equal("a", s.Model.AnalysisPresetId);
        Assert.Equal("", s.Model.CompositionPresetId);
    }

    [Fact]
    public void Get_returns_a_copy()
    {
        using var temp = new TempDirectory();
        var store = new JsonSettingsStore(temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance);

        store.Get().Issue.PublicationNames.Add("changed");

        Assert.DoesNotContain("changed", store.Get().Issue.PublicationNames);
    }

    [Fact]
    public void Tolerates_comments_unknown_fields_and_bad_numbers()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            {
              // comment
              "unknownSection": { "x": 1 },
              "collection": { "lookbackHours": -5, "maxTextChars": 10 },
              "model": { "rubrics": [], "maxParallelRequests": 0 },
            }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.Equal(1, s.Collection.LookbackHours);
        Assert.Equal(200, s.Collection.MaxTextChars);
        Assert.NotEmpty(s.Model.Rubrics);
        Assert.NotNull(s.Issue);
    }

    [Fact]
    public void Broken_file_is_kept_aside_and_defaults_restored()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, "{ not json");

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.Equal(24, s.Collection.LookbackHours);
        Assert.Single(Directory.GetFiles(temp.Path, "settings.json.broken-*"));
    }

    [Fact]
    public async Task Schedule_and_printing_are_repaired_on_save()
    {
        using var temp = new TempDirectory();
        var store = new JsonSettingsStore(temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance, CultureInfo.InvariantCulture);
        var s = store.Get();
        Assert.False(s.Schedule.Enabled);
        Assert.True(s.Schedule.RunMissedOnStartup);
        Assert.False(s.Output.PrintEnabled);
        Assert.Equal(8, s.Output.PrintMaxPages);

        s.Schedule.Rules =
        [
            new ScheduleRule { Time = "7:00", Days = [DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Monday] },
            new ScheduleRule { Time = "07:00", Days = [DayOfWeek.Monday, DayOfWeek.Friday] },
            new ScheduleRule { Time = "25:00" },
            new ScheduleRule { Time = "18:30", Days = [] },
            new ScheduleRule { Time = "18:30", Days = [(DayOfWeek)9] },
        ];
        s.Output.PrintCopies = 0;
        s.Output.PrintMaxPages = 5000;
        s.Output.PrinterName = "  Office  ";
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var saved = store.Get();
        var rule = Assert.Single(saved.Schedule.Rules);
        Assert.Equal("07:00", rule.Time);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], rule.Days);
        Assert.Equal((1, 999, "Office"), (saved.Output.PrintCopies, saved.Output.PrintMaxPages, saved.Output.PrinterName));
    }

    [Fact]
    public void Settings_without_a_schedule_section_get_defaults()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """{ "schedule": null, "output": { "pdfEnabled": true } }""");

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.NotNull(s.Schedule);
        Assert.Empty(s.Schedule.Rules);
        Assert.Equal(1, s.Output.PrintCopies);
    }
}
