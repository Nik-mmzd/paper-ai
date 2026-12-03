using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Pipeline;

/// <summary>How a run of <c>--run</c> went, from the best to the worst; the hosts turn it into an exit code.</summary>
public enum CommandLineResult
{
    /// <summary>The issue is ready, or there was nothing new.</summary>
    Ok,

    /// <summary>The issue is ready, but not every output was written.</summary>
    OutputFailed,

    /// <summary>The run failed or was stopped.</summary>
    RunFailed,
}

/// <summary>
/// <c>--run [--edition &lt;name&gt;]</c> of both hosts: one pass of the named edition, or of every edition one after
/// another; the result is the worst of them.
/// </summary>
public static class CommandLineRun
{
    /// <summary>
    /// The editions to run: the one named by its id or name, or all of them when <paramref name="edition"/> is empty.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No edition has that id or name.</exception>
    public static IReadOnlyList<Edition> Select(AppSettings settings, string? edition)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(edition))
            return settings.Editions;
        return [settings.FindEditionByIdOrName(edition) ?? throw new KeyNotFoundException($"There is no edition \"{edition.Trim()}\".")];
    }

    /// <summary>
    /// Runs the editions one after another; one that fails does not stop the others, cancellation does.
    /// <paramref name="starting"/> and <paramref name="finished"/> are called around each run.
    /// </summary>
    public static async Task<IReadOnlyList<RunOutcome>> RunAsync(
        RunService service, IReadOnlyList<Edition> editions, Action<Edition>? starting, Action<RunOutcome>? finished, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(editions);
        var outcomes = new List<RunOutcome>();
        foreach (var edition in editions)
        {
            if (ct.IsCancellationRequested)
                break;
            starting?.Invoke(edition);
            var outcome = await service.RunAsync(new RunOptions(RunTrigger.CommandLine) { EditionId = edition.Id }, null, ct);
            outcomes.Add(outcome);
            finished?.Invoke(outcome);
        }

        return outcomes;
    }

    /// <summary>How one run went.</summary>
    public static CommandLineResult Classify(RunOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome.Status switch
        {
            RunStatus.Succeeded when outcome.Outputs.Any(o => o.Error is not null) => CommandLineResult.OutputFailed,
            RunStatus.Succeeded or RunStatus.Empty => CommandLineResult.Ok,
            _ => CommandLineResult.RunFailed,
        };
    }

    /// <summary>The worst result of the runs; a pass stopped before any run is a failure.</summary>
    public static CommandLineResult Worst(IReadOnlyCollection<RunOutcome> outcomes, int expected)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var worst = outcomes.Select(Classify).DefaultIfEmpty(CommandLineResult.Ok).Max();
        return outcomes.Count < expected ? CommandLineResult.RunFailed : worst;
    }
}
