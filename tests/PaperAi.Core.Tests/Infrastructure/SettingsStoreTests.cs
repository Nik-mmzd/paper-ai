using System.Globalization;
using System.Text.Json;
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
        var e = Assert.Single(s.Editions);

        Assert.True(File.Exists(path));
        Assert.Equal((Edition.MainId, "Основное"), (e.Id, e.Name));
        Assert.Equal(24, e.Collection.LookbackHours);
        Assert.Equal(30, s.General.CacheTtlDays);
        Assert.True(s.General.RunMissedOnStartup);
        Assert.Equal(3, e.Collection.ThreadDepth);
        Assert.Equal(100, e.Collection.MaxItemsPerSource);
        Assert.Equal(500, e.Collection.MaxItemsPerRun);
        Assert.Equal(6000, e.Collection.MaxTextChars);
        Assert.Empty(s.Model.Presets);
        Assert.False(s.Model.IsModelSetUp);
        Assert.False(s.IsModelSetUp(e));
        Assert.Equal(3, e.Collection.DedupMemoryDays);
        Assert.True(e.Output.PdfEnabled);
        Assert.Equal("newspaper", e.Issue.Template);
        Assert.Equal("A4", e.Issue.PaperSize);
        Assert.Equal("ru", e.Content.IssueLanguage);
        Assert.Contains("Технологии", e.Content.Rubrics);
        Assert.True(s.Filters.EridEnabled);
        Assert.Equal(DefaultContent.PublicationNames("ru"), e.Issue.PublicationNames);
        Assert.Contains("Алгоритмы и факты", e.Issue.PublicationNames);
        Assert.Equal(PublicationNameMode.EachIssue, e.Issue.PublicationNameMode);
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
        var e = AppSettings.CreateDefault(new CultureInfo("ru-RU")).Editions[0];
        e.Content.Rubrics = ["Своя рубрика", "Разное"];

        DefaultContent.SwitchIssueLanguage(e, "English");

        Assert.Equal("en", e.Content.IssueLanguage);
        Assert.Equal(["Своя рубрика", "Разное"], e.Content.Rubrics);
        Assert.Equal(DefaultContent.EditorialInstructions("en"), e.Content.EditorialInstructions);
        Assert.Equal(DefaultContent.PublicationNames("en"), e.Issue.PublicationNames);
    }

    [Fact]
    public async Task A_name_picked_once_stays_and_is_replaced_only_when_removed_from_the_list()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("ru-RU"));
        var s = store.Get();
        s.Editions[0].Issue.PublicationNameMode = PublicationNameMode.Fixed;
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var chosen = store.Get().Editions[0].Issue.FixedPublicationName;
        Assert.Contains(chosen, s.Editions[0].Issue.PublicationNames);
        Assert.Equal(chosen, new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get().Editions[0].Issue.FixedPublicationName);
        Assert.All(Enumerable.Range(0, 20), _ => Assert.Equal(chosen, store.Get().Editions[0].Issue.PickPublicationName(Random.Shared)));

        s = store.Get();
        s.Editions[0].Issue.PublicationNames = ["Только это"];
        await store.SaveAsync(s, TestContext.Current.CancellationToken);
        Assert.Equal("Только это", store.Get().Editions[0].Issue.FixedPublicationName);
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

        var e = Assert.Single(store.Get().Editions);
        Assert.Equal("Main", e.Name);
        Assert.Equal("en", e.Content.IssueLanguage);
        Assert.Contains("Technology", e.Content.Rubrics);
    }

    [Fact]
    public async Task Saved_settings_survive_reload()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        var store = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, CultureInfo.InvariantCulture);

        var s = store.Get();
        s.Editions[0].Issue.PublicationNames = ["Утренний листок", "Вечерний листок"];
        s.Model.Presets.Add(new ModelPreset { Id = "p1", Name = "free", Model = "some/model:free", BaseUrl = "https://openrouter.ai/api/v1" });
        s.Filters.LinkPatterns.Add("ads.example.com");
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var reloaded = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();
        Assert.Equal(["Утренний листок", "Вечерний листок"], reloaded.Editions[0].Issue.PublicationNames);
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
        s.Editions.Add(new Edition { Id = "x", Name = "X", Models = { AnalysisPresetId = "gone", CompositionPresetId = "a" } });

        JsonSettingsStore.Normalize(s);

        Assert.Equal("anthropic-claude-haiku-5-5", s.Model.Presets[0].Name);
        Assert.Equal(1, s.Model.Presets[0].MaxParallelRequests);
        Assert.NotEqual("a", s.Model.Presets[1].Id);
        Assert.Equal("a", s.Model.AnalysisPresetId);
        Assert.Equal("", s.Model.CompositionPresetId);

        // An edition falls back to the defaults of the program when its preset is gone.
        var e = s.Editions[0];
        Assert.Equal(("", "a"), (e.Models.AnalysisPresetId, e.Models.CompositionPresetId));
        Assert.Equal("a", s.AnalysisPreset(e).Id);
        Assert.Equal("a", s.CompositionPreset(e).Id);
    }

    [Fact]
    public void An_edition_uses_its_own_presets_or_the_defaults_of_the_program()
    {
        var s = new AppSettings();
        s.Model.Presets =
        [
            new ModelPreset { Id = "cheap", Model = "small", BaseUrl = "http://x" },
            new ModelPreset { Id = "strong", Model = "big", BaseUrl = "http://y" },
        ];
        s.Model.AnalysisPresetId = "cheap";
        s.Model.CompositionPresetId = "strong";
        s.Editions =
        [
            new Edition { Id = "a", Name = "A" },
            new Edition { Id = "b", Name = "B", Models = { AnalysisPresetId = "strong" } },
            new Edition { Id = "c", Name = "C", Models = { CompositionPresetId = "cheap" } },
        ];
        JsonSettingsStore.Normalize(s);

        string Roles(string id) => $"{s.AnalysisPreset(s.FindEdition(id)!).Id}/{s.CompositionPreset(s.FindEdition(id)!).Id}";
        Assert.Equal("cheap/strong", Roles("a"));
        Assert.Equal("strong/strong", Roles("b"));
        Assert.Equal("cheap/cheap", Roles("c"));
    }

    [Fact]
    public void Settings_of_version_2_become_the_edition_main()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 2,
              "general": { "uiLanguage": "ru" },
              "collection": { "lookbackHours": 48, "issueMaxNews": 12 },
              "model": {
                "presets": [ { "id": "p", "name": "local", "provider": "ollama", "baseUrl": "http://localhost:11434/v1", "model": "qwen" } ],
                "analysisPresetId": "p",
                "issueLanguage": "uk",
                "rubrics": [ "Політика", "Різне" ],
                "editorialInstructions": "Пиши коротко.",
                "compositionBudgetChars": 12000,
                "maxCostPerRunUsd": 0.5
              },
              "issue": { "template": "digest", "publicationNames": [ "Перша" ], "publicationNameMode": "fixed", "fixedPublicationName": "Перша" },
              "output": { "pdfEnabled": false, "markdownEnabled": true, "markdownFolder": "D:/Out", "printEnabled": true },
              "schedule": { "enabled": true, "rules": [ { "days": [ "monday" ], "time": "07:30" } ], "runMissedOnStartup": false }
            }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        var e = Assert.Single(s.Editions);
        Assert.Equal((Edition.MainId, "Основное"), (e.Id, e.Name));
        Assert.Equal(("uk", "Пиши коротко.", 12000), (e.Content.IssueLanguage, e.Content.EditorialInstructions, e.Content.CompositionBudgetChars));
        Assert.Equal(["Політика", "Різне"], e.Content.Rubrics);
        Assert.Equal((48, 12), (e.Collection.LookbackHours, e.Collection.IssueMaxNews));
        Assert.Equal(("digest", PublicationNameMode.Fixed, "Перша"), (e.Issue.Template, e.Issue.PublicationNameMode, e.Issue.FixedPublicationName));
        Assert.Equal((false, true, "D:/Out", true), (e.Output.PdfEnabled, e.Output.MarkdownEnabled, e.Output.MarkdownFolder, e.Output.PrintEnabled));
        Assert.True(e.Schedule.Enabled);
        Assert.Equal("07:30", Assert.Single(e.Schedule.Rules).Time);
        Assert.False(s.General.RunMissedOnStartup);
        Assert.Equal(("", ""), (e.Models.AnalysisPresetId, e.Models.CompositionPresetId));
        Assert.Equal("p", s.AnalysisPreset(e).Id);
        Assert.Equal(0.5m, s.Model.MaxCostPerRunUsd);

        // The file is rewritten once in the new format, without the old sections.
        var json = File.ReadAllText(path);
        Assert.Contains("\"schemaVersion\": 3", json, StringComparison.Ordinal);
        Assert.Contains("\"editions\"", json, StringComparison.Ordinal);
        var again = JsonSerializer.Deserialize<JsonElement>(json);
        Assert.False(again.TryGetProperty("collection", out _));
        Assert.False(again.TryGetProperty("schedule", out _));
        Assert.False(again.GetProperty("model").TryGetProperty("rubrics", out _));
        Assert.False(again.GetProperty("model").TryGetProperty("issueLanguage", out _));
        Assert.False(again.GetProperty("editions")[0].GetProperty("schedule").TryGetProperty("runMissedOnStartup", out _));
    }

    [Fact]
    public void Settings_of_version_1_get_presets_and_an_edition()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 1,
              "model": { "cheap": { "provider": "ollama", "baseUrl": "http://localhost:11434/v1", "model": "qwen" },
                         "issueLanguage": "en", "rubrics": [ "Tech", "Other" ] },
              "issue": { "paperSize": "A5" }
            }
            """);

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("en-US")).Get();

        var e = Assert.Single(s.Editions);
        Assert.Equal((Edition.MainId, "Main", "A5"), (e.Id, e.Name, e.Issue.PaperSize));
        Assert.Equal(["Tech", "Other"], e.Content.Rubrics);
        Assert.Equal("cheap", s.AnalysisPreset(e).Id);
    }

    [Fact]
    public void Editions_get_unique_ids_and_names()
    {
        var s = new AppSettings();
        s.Editions =
        [
            new Edition { Id = "a", Name = "  Утро  " },
            new Edition { Id = "a", Name = "утро" },
            new Edition { Id = "", Name = "" },
        ];

        JsonSettingsStore.Normalize(s, new CultureInfo("ru-RU"));

        Assert.Equal(3, s.Editions.Select(e => e.Id).Distinct().Count());
        Assert.Equal("a", s.Editions[0].Id);
        Assert.Equal(["Утро", "утро (2)", "Основное"], s.Editions.Select(e => e.Name));
        Assert.All(s.Editions, e => Assert.NotEmpty(e.Content.Rubrics));

        var long1 = new string('x', 100);
        s.Editions = [new Edition { Id = "a", Name = long1 }, new Edition { Id = "b", Name = long1 }];
        JsonSettingsStore.Normalize(s);
        Assert.Equal(JsonSettingsStore.MaxEditionNameLength, s.Editions[0].Name.Length);
        Assert.Equal(JsonSettingsStore.MaxEditionNameLength, s.Editions[1].Name.Length);
        Assert.EndsWith(" (2)", s.Editions[1].Name, StringComparison.Ordinal);
    }

    [Fact]
    public void A_copy_of_an_edition_shares_nothing_with_it()
    {
        var original = Edition.CreateDefault("a", "A", "ru");
        original.Schedule.Rules.Add(new ScheduleRule { Time = "08:00" });

        var copy = original.Copy("b", "B");
        copy.Content.Rubrics.Add("Новая");
        copy.Schedule.Rules[0].Time = "09:00";

        Assert.Equal(("b", "B"), (copy.Id, copy.Name));
        Assert.DoesNotContain("Новая", original.Content.Rubrics);
        Assert.Equal("08:00", original.Schedule.Rules[0].Time);
        Assert.Equal(original.Issue.PublicationNames, copy.Issue.PublicationNames);
    }

    [Fact]
    public void Editions_are_found_by_id_or_by_name_ignoring_case()
    {
        var s = new AppSettings { Editions = [Edition.CreateDefault("a1", "Вечерняя", "ru"), Edition.CreateDefault("b2", "Tech", "en")] };

        Assert.Equal("b2", s.FindEditionByIdOrName("tech")!.Id);
        Assert.Equal("a1", s.FindEditionByIdOrName(" вечерняя ")!.Id);
        Assert.Equal("a1", s.FindEditionByIdOrName("a1")!.Id);
        Assert.Null(s.FindEditionByIdOrName("Утренняя"));
        Assert.Equal("a1", s.EditionOrFirst("missing").Id);
    }

    [Fact]
    public void Get_returns_a_copy()
    {
        using var temp = new TempDirectory();
        var store = new JsonSettingsStore(temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance);

        store.Get().Editions[0].Issue.PublicationNames.Add("changed");

        Assert.DoesNotContain("changed", store.Get().Editions[0].Issue.PublicationNames);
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

        var e = Assert.Single(s.Editions);
        Assert.Equal(1, e.Collection.LookbackHours);
        Assert.Equal(200, e.Collection.MaxTextChars);
        Assert.NotEmpty(e.Content.Rubrics);
        Assert.NotNull(e.Issue);
    }

    [Fact]
    public void Broken_file_is_kept_aside_and_defaults_restored()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, "{ not json");

        var s = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();

        Assert.Equal(24, s.Editions[0].Collection.LookbackHours);
        Assert.Single(Directory.GetFiles(temp.Path, "settings.json.broken-*"));
    }

    [Fact]
    public async Task Schedule_and_printing_are_repaired_on_save()
    {
        using var temp = new TempDirectory();
        var store = new JsonSettingsStore(temp.Combine("settings.json"), NullLogger<JsonSettingsStore>.Instance, CultureInfo.InvariantCulture);
        var s = store.Get();
        var e = s.Editions[0];
        Assert.False(e.Schedule.Enabled);
        Assert.True(s.General.RunMissedOnStartup);
        Assert.False(e.Output.PrintEnabled);
        Assert.Equal(8, e.Output.PrintMaxPages);

        e.Schedule.Rules =
        [
            new ScheduleRule { Time = "7:00", Days = [DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Monday] },
            new ScheduleRule { Time = "07:00", Days = [DayOfWeek.Monday, DayOfWeek.Friday] },
            new ScheduleRule { Time = "25:00" },
            new ScheduleRule { Time = "18:30", Days = [] },
            new ScheduleRule { Time = "18:30", Days = [(DayOfWeek)9] },
        ];
        e.Output.PrintCopies = 0;
        e.Output.PrintMaxPages = 5000;
        e.Output.PrinterName = "  Office  ";
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var saved = store.Get().Editions[0];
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

        var e = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get().Editions[0];

        Assert.NotNull(e.Schedule);
        Assert.Empty(e.Schedule.Rules);
        Assert.Equal(1, e.Output.PrintCopies);
    }
}
