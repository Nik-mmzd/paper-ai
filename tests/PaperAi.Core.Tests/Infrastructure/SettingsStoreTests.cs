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
        Assert.Equal(4, s.Model.MaxParallelRequests);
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
        s.Model.Cheap.Model = "some/model:free";
        s.Filters.LinkPatterns.Add("ads.example.com");
        await store.SaveAsync(s, TestContext.Current.CancellationToken);

        var reloaded = new JsonSettingsStore(path, NullLogger<JsonSettingsStore>.Instance).Get();
        Assert.Equal(["Утренний листок", "Вечерний листок"], reloaded.Issue.PublicationNames);
        Assert.Equal("some/model:free", reloaded.Model.Cheap.Model);
        Assert.Equal(["ads.example.com"], reloaded.Filters.LinkPatterns);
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
        Assert.Equal(1, s.Model.MaxParallelRequests);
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
