using PaperAi.Core.Output;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;
using PaperAi.UI.Components;
using PaperAi.UI.Runs;

namespace PaperAi.UI.Tests;

public class RunTextTests
{
    private static UiMessage Describe(RunStatus status, RunCounters? counters = null, string? error = null, long? issueId = null,
        IReadOnlyList<OutputResult>? outputs = null)
        => RunText.Describe(Ui.Localizer("en"), new RunOutcome(1, status, issueId, null, counters ?? new RunCounters(), error, outputs ?? []));

    [Fact]
    public void Success_names_the_issue()
    {
        var message = Describe(RunStatus.Succeeded, issueId: 4);

        Assert.Equal(NoticeKind.Success, message.Kind);
        Assert.Contains("4", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_of_another_edition_is_named()
    {
        var outcome = new RunOutcome(1, RunStatus.Cancelled, null, null, new RunCounters(), null, []) { EditionName = "Tech" };

        Assert.StartsWith("Tech: ", RunText.Describe(Ui.Localizer("en"), outcome, withEdition: true).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Tech", RunText.Describe(Ui.Localizer("en"), outcome).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Failed_output_is_a_warning_with_details()
    {
        var message = Describe(RunStatus.Succeeded, issueId: 4, outputs: [new OutputResult("pdf", null, "printer exploded")]);

        Assert.Equal(NoticeKind.Warning, message.Kind);
        Assert.Contains("PDF", message.Text, StringComparison.Ordinal);
        Assert.Contains("printer exploded", message.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Failure_keeps_the_technical_error_in_details_only()
    {
        var message = Describe(RunStatus.Failed, error: "HTTP 500 from provider");

        Assert.Equal(NoticeKind.Error, message.Kind);
        Assert.DoesNotContain("HTTP 500", message.Text, StringComparison.Ordinal);
        Assert.Equal("HTTP 500 from provider", message.Detail);
    }

    [Fact]
    public void Empty_run_explains_why()
    {
        Assert.Equal(NoticeKind.Warning, Describe(RunStatus.Empty).Kind);
        Assert.Equal(NoticeKind.Warning, Describe(RunStatus.Empty, new RunCounters { Sources = 2, FailedSources = 2 }).Kind);
        Assert.Equal(NoticeKind.Info, Describe(RunStatus.Empty, new RunCounters { Sources = 2 }).Kind);
    }
}
