using PaperAi.Core.Output;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Platform;
using PaperAi.Core.Storage;
using PaperAi.UI.Runs;

namespace PaperAi.UI.Tests;

public class RunNoticeTests
{
    private static RunOutcome Outcome(RunStatus status, long? issueId = null, string? error = null, RunCounters? counters = null, params OutputResult[] outputs) =>
        new(1, status, issueId, null, counters ?? new RunCounters { Notes = 9, Sources = 2 }, error, outputs);

    [Fact]
    public void A_new_issue_tells_its_number_and_size()
    {
        var notice = RunNotice.For(Ui.Localizer("ru"), Outcome(RunStatus.Succeeded, 7, outputs: new OutputResult(OutputIds.Pdf, "a.pdf", null)))!;

        Assert.Equal("Выпуск № 7 готов", notice.Title);
        Assert.Equal("Заметок: 9. Щёлкните, чтобы открыть.", notice.Message);
        Assert.Equal(NotificationKind.Info, notice.Kind);
    }

    [Fact]
    public void With_several_editions_the_title_names_the_edition_and_the_number_counts_in_it()
    {
        var outcome = Outcome(RunStatus.Succeeded, 40) with
        {
            Issue = new PaperAi.Core.Issues.IssueData
            {
                PublicationName = "AI Times", Language = "ru", CreatedAt = default, PeriodFrom = default, PeriodTo = default,
                Sections = [], Stats = new PaperAi.Core.Issues.IssueStats(), Number = 3,
            },
            EditionId = "e", EditionName = "Вечерняя",
        };

        Assert.Equal("«Вечерняя»: Выпуск № 3 готов", RunNotice.For(Ui.Localizer("ru"), outcome, withEdition: true)!.Title);
        Assert.Equal("Выпуск № 3 готов", RunNotice.For(Ui.Localizer("ru"), outcome)!.Title);
        Assert.Equal("Evening: No new issue", RunNotice.For(Ui.Localizer("en"),
            Outcome(RunStatus.Empty) with { EditionName = "Evening" }, withEdition: true)!.Title);
    }

    [Fact]
    public void Printing_results_are_reported()
    {
        var l = Ui.Localizer("en");

        var printed = RunNotice.For(l, Outcome(RunStatus.Succeeded, 7, outputs: new OutputResult(OutputIds.Print, "Office", null)))!;
        var tooLong = RunNotice.For(l, Outcome(RunStatus.Succeeded, 7,
            outputs: OutputResult.Failed(OutputIds.Print, new PageLimitExceededException(12, 8, "Office"))))!;
        var noPrinter = RunNotice.For(l, Outcome(RunStatus.Succeeded, 7,
            outputs: OutputResult.Failed(OutputIds.Print, new PrinterUnavailableException("Office"))))!;
        var noDefault = RunNotice.For(l, Outcome(RunStatus.Succeeded, 7,
            outputs: OutputResult.Failed(OutputIds.Print, new PrinterUnavailableException(""))))!;

        Assert.Contains("Sent to the printer Office.", printed.Message, StringComparison.Ordinal);
        Assert.Equal(NotificationKind.Info, printed.Kind);
        Assert.Contains("Not printed: 12 pages, while at most 8 are allowed.", tooLong.Message, StringComparison.Ordinal);
        Assert.Equal(NotificationKind.Warning, tooLong.Kind);
        Assert.Contains("the printer Office is not available", noPrinter.Message, StringComparison.Ordinal);
        Assert.Contains("Windows has no default printer", noDefault.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_file_output_is_a_warning()
    {
        var notice = RunNotice.For(Ui.Localizer("en"), Outcome(RunStatus.Succeeded, 7, outputs: new OutputResult(OutputIds.Pdf, null, "disk full")))!;

        Assert.Contains("Not saved: PDF.", notice.Message, StringComparison.Ordinal);
        Assert.Equal(NotificationKind.Warning, notice.Kind);
    }

    [Fact]
    public void Empty_failed_and_cancelled_runs()
    {
        var l = Ui.Localizer("en");

        var empty = RunNotice.For(l, Outcome(RunStatus.Empty))!;
        var sourcesFailed = RunNotice.For(l, Outcome(RunStatus.Empty, counters: new RunCounters { Sources = 2, FailedSources = 2 }))!;
        var failed = RunNotice.For(l, Outcome(RunStatus.Failed, error: new string('x', 400)))!;

        Assert.Equal(("No new issue", NotificationKind.Info), (empty.Title, empty.Kind));
        Assert.Equal(NotificationKind.Warning, sourcesFailed.Kind);
        Assert.Equal(("Collection failed", NotificationKind.Error), (failed.Title, failed.Kind));
        Assert.True(failed.Message.Length <= RunNotice.MaxMessage);
        Assert.EndsWith("Click to open.", failed.Message, StringComparison.Ordinal);
        Assert.Null(RunNotice.For(l, Outcome(RunStatus.Cancelled)));
    }

    [Fact]
    public void Spending_limit_is_mentioned()
    {
        var l = Ui.Localizer("en");

        var partly = RunNotice.For(l, Outcome(RunStatus.Succeeded, 7) with { StoppedByBudget = true })!;
        var nothing = RunNotice.For(l, Outcome(RunStatus.Empty) with { StoppedByBudget = true })!;

        Assert.Equal(NotificationKind.Warning, partly.Kind);
        Assert.Contains("spending limit", partly.Message, StringComparison.Ordinal);
        Assert.Equal("Spending limit reached", nothing.Title);
    }
}
