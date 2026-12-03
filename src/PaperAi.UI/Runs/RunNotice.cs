using Microsoft.Extensions.Localization;
using PaperAi.Core.Output;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Platform;
using PaperAi.Core.Storage;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Runs;

/// <summary>A system notification about a finished run.</summary>
/// <param name="Title">First line.</param>
/// <param name="Message">One or two sentences.</param>
/// <param name="Kind">Look.</param>
public sealed record RunNotice(string Title, string Message, NotificationKind Kind)
{
    // Limits of a Windows tray notification.
    internal const int MaxTitle = 63;
    internal const int MaxMessage = 255;

    /// <summary>
    /// The notification for a finished run, or <c>null</c> when nothing should be shown (cancelled runs).
    /// <paramref name="withEdition"/> puts the name of the edition into the title.
    /// </summary>
    public static RunNotice? For(IStringLocalizer<Strings> l, RunOutcome outcome, bool withEdition = false)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(outcome);
        RunNotice Create(string title, IEnumerable<string> lines, NotificationKind kind) =>
            Make(withEdition && outcome.EditionName.Length > 0 ? l["Run_WithEdition", outcome.EditionName, title] : title, lines, kind);

        switch (outcome.Status)
        {
            case RunStatus.Succeeded:
            {
                var lines = new List<string> { l["Notify_Notes", outcome.Counters.Notes] };
                var kind = NotificationKind.Info;
                foreach (var output in outcome.Outputs)
                {
                    if (output.OutputId == OutputIds.Print)
                    {
                        lines.Add(output switch
                        {
                            { Error: null } => l["Notify_Printed", output.Path ?? ""],
                            { PageLimit: { } limit } => l["Notify_NotPrintedLimit", output.Pages ?? 0, limit],
                            { PrinterUnavailable: true, Path: null or "" } => l["Notify_NoDefaultPrinter"],
                            { PrinterUnavailable: true } => l["Notify_PrinterUnavailable", output.Path ?? ""],
                            _ => l["Notify_PrintFailed"],
                        });
                    }
                    else if (output.Error is not null)
                        lines.Add(l["Notify_OutputFailed", RunText.OutputName(l, output.OutputId)]);
                    else
                        continue;

                    if (output.Error is not null)
                        kind = NotificationKind.Warning;
                }

                if (outcome.StoppedByBudget)
                {
                    lines.Add(l["Notify_BudgetPartly"]);
                    kind = NotificationKind.Warning;
                }

                lines.Add(l["Notify_ClickToOpen"]);
                return Create(l["Notify_IssueReady", outcome.IssueNumber ?? 0], lines, kind);
            }

            case RunStatus.Empty when outcome.StoppedByBudget:
                return Create(l["Notify_BudgetTitle"], [l["Notify_Budget"]], NotificationKind.Warning);

            case RunStatus.Empty when outcome.Counters.Sources > 0 && outcome.Counters.FailedSources >= outcome.Counters.Sources:
                return Create(l["Notify_EmptyTitle"], [l["Notify_SourcesFailed"]], NotificationKind.Warning);

            case RunStatus.Empty:
                return Create(l["Notify_EmptyTitle"], [l["Notify_Empty"]], NotificationKind.Info);

            case RunStatus.Cancelled:
                return null;

            default:
                return Create(l["Notify_FailedTitle"], [Shorten(outcome.Error ?? "", 160), l["Notify_ClickToOpen"]], NotificationKind.Error);
        }
    }

    private static RunNotice Make(string title, IEnumerable<string> lines, NotificationKind kind) =>
        new(Shorten(title, MaxTitle), Shorten(string.Join(" ", lines.Where(x => !string.IsNullOrWhiteSpace(x))), MaxMessage), kind);

    private static string Shorten(string text, int max)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }
}
