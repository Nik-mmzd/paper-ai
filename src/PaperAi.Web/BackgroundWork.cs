using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Updates;
using PaperAi.UI.Runs;

namespace PaperAi.Web;

/// <summary>
/// The schedule and the update check while the server runs. On stop (Ctrl+C, the terminal closed, the system
/// shutting down) a running collection is cancelled, its posts stay queued, and the schedule state is stored.
/// </summary>
internal sealed class BackgroundWork(IServiceProvider services, ILogger<BackgroundWork> logger) : IHostedService
{
    private static readonly TimeSpan StopWaitLimit = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        services.GetRequiredService<BackgroundRuns>().Start();
        services.GetRequiredService<UpdateChecker>().Start();
        logger.LogInformation("Schedule and update check started");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var runs = services.GetRequiredService<RunCoordinator>();
        if (runs.IsRunning)
        {
            logger.LogInformation("Stopping the running collection before exit");
            runs.Cancel();
            await Task.WhenAny(runs.WhenIdleAsync(), Task.Delay(StopWaitLimit, cancellationToken));
        }

        await Task.WhenAll(
            services.GetRequiredService<BackgroundRuns>().StopAsync(),
            services.GetRequiredService<UpdateChecker>().StopAsync());
        logger.LogInformation("Schedule state stored");
    }
}
