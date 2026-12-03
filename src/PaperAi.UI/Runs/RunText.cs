using System.Text;
using Microsoft.Extensions.Localization;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Storage;
using PaperAi.UI.Components;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Runs;

/// <summary>Plain-language texts about runs.</summary>
public static class RunText
{
    /// <summary>Name of a pipeline step.</summary>
    public static string Stage(IStringLocalizer<Strings> l, RunStage stage) => l[$"RunStage_{stage}"];

    /// <summary>
    /// The message shown after a run started from the interface; <paramref name="withEdition"/> names the edition,
    /// for a run of an edition other than the one on screen.
    /// </summary>
    public static UiMessage Describe(IStringLocalizer<Strings> l, RunOutcome outcome, bool withEdition = false)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var message = DescribeCore(l, outcome);
        return withEdition && outcome.EditionName.Length > 0
            ? message with { Text = l["Run_WithEdition", outcome.EditionName, message.Text] }
            : message;
    }

    private static UiMessage DescribeCore(IStringLocalizer<Strings> l, RunOutcome outcome)
    {
        var c = outcome.Counters;
        if (outcome.StoppedByBudget)
            return new UiMessage(NoticeKind.Warning, l["Run_StoppedByBudget"], outcome.Error);
        switch (outcome.Status)
        {
            case RunStatus.Succeeded:
            {
                var failedOutputs = outcome.Outputs.Where(o => o.Error is not null).ToList();
                var detail = new StringBuilder(Counters(l, c));
                foreach (var output in failedOutputs)
                    detail.AppendLine().Append(OutputName(l, output.OutputId)).Append(": ").Append(output.Error);
                if (outcome.Error is not null)
                    detail.AppendLine().Append(outcome.Error);

                var number = outcome.IssueNumber ?? 0;
                if (failedOutputs.Count > 0)
                {
                    var names = string.Join(", ", failedOutputs.Select(o => OutputName(l, o.OutputId)));
                    return new UiMessage(NoticeKind.Warning, l["Run_SucceededOutputFailed", number, names], detail.ToString());
                }

                return outcome.Error is null
                    ? new UiMessage(NoticeKind.Success, l["Run_Succeeded", number], detail.ToString())
                    : new UiMessage(NoticeKind.Warning, l["Run_SucceededPartly", number], detail.ToString());
            }

            case RunStatus.Empty:
                if (c.Sources == 0)
                    return new UiMessage(NoticeKind.Warning, l["Run_EmptyNoSources"]);
                if (c.FailedSources >= c.Sources)
                    return new UiMessage(NoticeKind.Warning, l["Run_EmptySourcesFailed"], Counters(l, c));
                return new UiMessage(NoticeKind.Info, l["Run_Empty"], Counters(l, c));

            case RunStatus.Cancelled:
                return new UiMessage(NoticeKind.Info, l["Run_Cancelled"]);

            default:
                return new UiMessage(NoticeKind.Error, l["Run_Failed"], outcome.Error);
        }
    }

    /// <summary>A few words about a finished run, for the sidebar.</summary>
    public static string Short(IStringLocalizer<Strings> l, RunOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.StoppedByBudget && outcome.Status != RunStatus.Succeeded)
            return l["RunShort_Budget"];
        return outcome.Status switch
        {
            RunStatus.Succeeded => l["RunShort_Succeeded", outcome.IssueNumber ?? 0],
            RunStatus.Empty => l["RunShort_Empty"],
            RunStatus.Cancelled => l["RunShort_Cancelled"],
            _ => l["RunShort_Failed"],
        };
    }

    /// <summary>A one-line description of a logged run, for "last collection".</summary>
    public static string Status(IStringLocalizer<Strings> l, RunRecord run) => run.Status switch
    {
        RunStatus.Running => l["LastRun_Running"],
        RunStatus.Succeeded when (run.IssueNumber ?? run.IssueId) is { } number => l["LastRun_Succeeded", number],
        RunStatus.Succeeded => l["LastRun_SucceededNoIssue"],
        RunStatus.Empty => l["LastRun_Empty"],
        RunStatus.Cancelled => l["LastRun_Cancelled"],
        _ => l["LastRun_Failed"],
    };

    /// <summary>Display name of an output.</summary>
    public static string OutputName(IStringLocalizer<Strings> l, string outputId)
    {
        var text = l[$"Output_{outputId}"];
        return text.ResourceNotFound ? outputId : text.Value;
    }

    private static string Counters(IStringLocalizer<Strings> l, RunCounters c) =>
        l["Run_Counters", c.Sources, c.FailedSources, c.Candidates, c.AdsByRules + c.AdsByModel, c.Notes];
}
