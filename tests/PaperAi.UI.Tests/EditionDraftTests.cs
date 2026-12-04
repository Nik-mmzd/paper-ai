using PaperAi.Core.Issues;
using PaperAi.Core.Settings;
using PaperAi.Plugins;
using PaperAi.UI.Forms;

namespace PaperAi.UI.Tests;

public class EditionDraftTests
{
    private static readonly FileFormatChoice Epub = new("books:epub", new LocalizedText("EPUB"), ".epub", "books");

    [Fact]
    public void Round_trip_keeps_the_edition()
    {
        var edition = Edition.CreateDefault("tech", "Tech", "en");
        edition.Models.AnalysisPresetId = "cheap";
        edition.Collection.IssueMaxNews = 12;
        edition.Output.MarkdownEnabled = true;
        edition.Output.MarkdownFolder = @"D:\News";
        edition.Schedule.Enabled = true;
        edition.Schedule.Rules = [new ScheduleRule { Time = "07:30", Days = [DayOfWeek.Monday] }];

        var draft = EditionDraft.From(edition, []);
        var saved = Edition.CreateDefault("tech", "Other", "ru");
        draft.ApplyTo(saved);

        Assert.Equal("Tech", saved.Name);
        Assert.Equal("en", saved.Content.IssueLanguage);
        Assert.Equal(edition.Content.Rubrics, saved.Content.Rubrics);
        Assert.Equal(edition.Issue.PublicationNames, saved.Issue.PublicationNames);
        Assert.Equal("cheap", saved.Models.AnalysisPresetId);
        Assert.Equal(12, saved.Collection.IssueMaxNews);
        Assert.True(saved.Output.MarkdownEnabled);
        Assert.Equal(@"D:\News", saved.Output.MarkdownFolder);
        Assert.True(saved.Schedule.Enabled);
        Assert.Equal("07:30", Assert.Single(saved.Schedule.Rules).Time);
        Assert.False(draft.IsDirty);
    }

    [Fact]
    public void Each_tab_knows_its_own_changes()
    {
        var draft = EditionDraft.From(Edition.CreateDefault("main", "Main", "en"), []);

        draft.Name = "  Main  ";
        Assert.False(draft.IsDirty);

        draft.Name = "Morning   news";
        Assert.True(draft.IsTabDirty(EditionTab.General));
        Assert.False(draft.IsTabDirty(EditionTab.Content));
        Assert.False(draft.IsTabDirty(EditionTab.Schedule));

        draft.IssueNews = 5;
        draft.Schedule.SetEnabled(true);
        Assert.True(draft.IsTabDirty(EditionTab.Content));
        Assert.True(draft.IsTabDirty(EditionTab.Schedule));
        Assert.False(draft.IsTabDirty(EditionTab.Sources));

        var saved = Edition.CreateDefault("main", "Main", "en");
        draft.ApplyTo(saved);
        Assert.Equal("Morning news", saved.Name);
        draft.MarkSaved();
        Assert.False(draft.IsDirty);
    }

    [Fact]
    public void Saving_changed_tabs_keeps_what_another_window_saved_on_the_others()
    {
        var draft = EditionDraft.From(Edition.CreateDefault("main", "Main", "en"), []);
        draft.Rubrics = "Science";

        // Meanwhile another window turned the schedule on and renamed the edition.
        var saved = Edition.CreateDefault("main", "Main", "en");
        saved.Name = "Morning";
        saved.Schedule.Enabled = true;
        saved.Schedule.Rules = [new ScheduleRule { Time = "06:00", Days = [DayOfWeek.Monday] }];
        draft.ApplyTo(saved, changedOnly: true);

        Assert.Equal(["Science"], saved.Content.Rubrics);
        Assert.Equal("Morning", saved.Name);
        Assert.True(saved.Schedule.Enabled);
        Assert.Equal("06:00", Assert.Single(saved.Schedule.Rules).Time);
    }

    [Fact]
    public void A_new_language_replaces_untouched_defaults_and_offers_to_replace_the_rest()
    {
        var draft = EditionDraft.From(Edition.CreateDefault("main", "Main", "ru"), []);
        draft.Rubrics = "Наука\nКосмос";

        draft.SetIssueLanguage("Українська");

        Assert.Equal("uk", draft.IssueLanguage);
        Assert.Equal("Наука\nКосмос", draft.Rubrics);
        Assert.Equal(DefaultContent.EditorialInstructions("uk"), draft.Instructions);
        Assert.Equal(DefaultContent.PublicationNames("uk"), TextLines.Split(draft.PublicationNames));
        Assert.Equal(LanguageParts.Rubrics, draft.LanguageNotice);
        Assert.Equal(LanguageParts.Rubrics, draft.NotDefault);
        Assert.True(draft.IsTabDirty(EditionTab.General));
        Assert.True(draft.IsTabDirty(EditionTab.Content));

        draft.ReplaceParts(draft.LanguageNotice);

        Assert.Equal(DefaultContent.Rubrics("uk"), TextLines.Split(draft.Rubrics));
        Assert.Equal(LanguageParts.None, draft.LanguageNotice);
        Assert.Equal(LanguageParts.None, draft.NotDefault);
    }

    [Fact]
    public void A_fixed_name_stays_among_the_names()
    {
        var draft = EditionDraft.From(Edition.CreateDefault("main", "Main", "en"), []);

        draft.SetNameMode(true);
        Assert.Contains(draft.FixedPublication, TextLines.Split(draft.PublicationNames));

        draft.PublicationNames = "The Daily\nThe Weekly";
        draft.OnNamesChanged();
        Assert.Contains(draft.FixedPublication, new[] { "The Daily", "The Weekly" });

        var first = draft.FixedPublication;
        draft.PickAnotherName();
        Assert.NotEqual(first, draft.FixedPublication);
    }

    [Fact]
    public void Formats_of_plugins_not_loaded_keep_their_settings()
    {
        var edition = Edition.CreateDefault("main", "Main", "en");
        edition.Output.Formats =
        [
            new FormatOutputSettings { Id = "gone:docx", Enabled = true, Folder = @"D:\Docs" },
            new FormatOutputSettings { Id = "books:epub", Enabled = false },
        ];

        var draft = EditionDraft.From(edition, [Epub]);
        var epub = Assert.Single(draft.Formats);
        epub.Enabled = true;
        epub.Folder = @" D:\Books ";
        Assert.True(draft.IsTabDirty(EditionTab.Schedule));
        draft.ApplyTo(edition);

        Assert.Collection(edition.Output.Formats.OrderBy(f => f.Id),
            f => Assert.Equal(("books:epub", true, @"D:\Books"), (f.Id, f.Enabled, f.Folder)),
            f => Assert.Equal(("gone:docx", true, @"D:\Docs"), (f.Id, f.Enabled, f.Folder)));
    }
}
