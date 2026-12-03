using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using PaperAi.Core;
using PaperAi.Core.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.UI;
using PaperAi.UI.Resources;
using PaperAi.UI.Runs;
using PaperAi.Web.Platform;
using Serilog;
using Serilog.Events;

namespace PaperAi.Web;

/// <summary>
/// Entry of the web mode. Without arguments it starts the built-in server on this computer, opens the interface in
/// the browser and keeps working (and collecting on schedule) until stopped. <c>--run</c> performs one pass with the
/// current settings, hands the issue to the outputs and exits. One copy runs per data folder; starting another one
/// opens the browser on the running copy.
/// </summary>
internal static class Program
{
    /// <summary>Exit codes, the same as those of the Windows application.</summary>
    internal static class ExitCodes
    {
        public const int Ok = 0;
        public const int RunFailed = 1;
        public const int OutputFailed = 2;
        public const int StartupFailed = 3;

        /// <summary>Another copy of Paper AI is running with the same data folder.</summary>
        public const int AlreadyRunning = 4;
    }

    private const string ConsoleTemplate = "[{Level:u3}] {Message:lj}{NewLine}{Exception}";

    public static async Task<int> Main(string[] args)
    {
        WebOptions options;
        try
        {
            options = WebOptions.Parse(args);
        }
        catch (FormatException e)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(WebOptions.Usage);
            return ExitCodes.StartupFailed;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(WebOptions.Usage);
            return ExitCodes.Ok;
        }

        PortableAppPaths paths;
        ILoggerFactory loggerFactory;
        try
        {
            paths = PortableAppPaths.Resolve(AppContext.BaseDirectory, options.DataDirectory);
            paths.EnsureCreated();
            // The terminal shows warnings and errors; everything goes to the log file.
            loggerFactory = LogSetup.CreateLoggerFactory(paths.LogsDirectory, configure: c => c.WriteTo.Console(
                restrictedToMinimumLevel: LogEventLevel.Warning, outputTemplate: ConsoleTemplate, standardErrorFromLevel: LogEventLevel.Verbose,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Paper AI cannot use its data folder: {e.Message}");
            return ExitCodes.StartupFailed;
        }

        using (loggerFactory)
        {
            var logger = loggerFactory.CreateLogger("PaperAi.Web");
            try
            {
                using var instance = InstanceLock.TryAcquire(paths.DataDirectory);
                if (instance is null)
                    return HandleSecondCopy(options, paths, logger);

                logger.LogInformation("Paper AI {Version} starting{Mode} on {System}; data folder {Data}",
                    typeof(Program).Assembly.GetName().Version, options.RunOnce ? " in --run mode" : "", RuntimeInformation.OSDescription, paths.DataDirectory);
                return options.RunOnce
                    ? await RunOnceAsync(paths, options.Edition, loggerFactory, logger)
                    : await ServeAsync(options, paths, loggerFactory, instance, logger);
            }
            catch (Exception e)
            {
                logger.LogCritical(e, "Startup failed");
                return ExitCodes.StartupFailed;
            }
        }
    }

    /// <summary>Starts the server and waits until it is stopped.</summary>
    private static async Task<int> ServeAsync(WebOptions options, PortableAppPaths paths, ILoggerFactory loggerFactory, InstanceLock instance, Microsoft.Extensions.Logging.ILogger logger)
    {
        var port = ChoosePort(options.Port);
        var app = WebServer.Build(paths, loggerFactory, b => b.WebHost.ConfigureKestrel(k => k.ListenLocalhost(port)));
        await using (app)
        {
            await app.Services.InitializePaperAiAsync(CancellationToken.None);
            UiCulture.Apply(app.Services.GetRequiredService<ISettingsStore>().Get().General.UiLanguage);
            var l = app.Services.GetRequiredService<IStringLocalizer<Strings>>();

            // Closing the terminal window stops the program the same way as Ctrl+C, so that the schedule state is stored.
            using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, c =>
            {
                c.Cancel = true;
                app.Lifetime.StopApplication();
            });
            app.Lifetime.ApplicationStopping.Register(() => Say(l["Web_ConsoleStopping"]));

            await app.StartAsync();
            var address = $"http://localhost:{port}/";
            instance.PublishAddress(address);
            logger.LogInformation("Interface at {Address}", address);

            if (port != options.Port)
                Say(l["Web_ConsolePortBusy", options.Port, port]);
            Say(l["Web_ConsoleRunning", address]);
            if (options.OpenBrowser)
                Browser.TryOpen(address, logger);
            Say(l["Web_ConsoleOpen"]);
            Say(l["Web_ConsoleKeep"]);

            await app.WaitForShutdownAsync();
            logger.LogInformation("Stopped");
            return ExitCodes.Ok;
        }
    }

    /// <summary>
    /// One pass of the edition named by <c>--edition</c>, or of every edition one after another, like
    /// <c>PaperAi.exe --run</c> on Windows; the exit code is the worst of them.
    /// </summary>
    private static async Task<int> RunOnceAsync(PortableAppPaths paths, string? edition, ILoggerFactory loggerFactory, Microsoft.Extensions.Logging.ILogger logger)
    {
        await using var services = new ServiceCollection().AddPaperAiWeb(paths, loggerFactory).BuildServiceProvider();
        await services.InitializePaperAiAsync(CancellationToken.None);
        UiCulture.Apply(services.GetRequiredService<ISettingsStore>().Get().General.UiLanguage);
        var l = services.GetRequiredService<IStringLocalizer<Strings>>();

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            // The first Ctrl+C stops the pass cleanly (its posts stay queued); the second one ends the process.
            e.Cancel = !cancel.IsCancellationRequested;
            cancel.Cancel();
        };

        var settings = services.GetRequiredService<ISettingsStore>().Get();
        IReadOnlyList<Edition> editions;
        try
        {
            editions = CommandLineRun.Select(settings, edition);
        }
        catch (KeyNotFoundException e)
        {
            // The terminal gets the message in the interface language; the log line would only repeat it there.
            logger.LogInformation("--run did nothing: {Error}", e.Message);
            Say(l["Web_ConsoleNoEdition", edition ?? "", string.Join(", ", settings.Editions.Select(x => x.Name))], error: true);
            return ExitCodes.StartupFailed;
        }

        var several = editions.Count > 1;
        var outcomes = await CommandLineRun.RunAsync(services.GetRequiredService<RunService>(), editions,
            e =>
            {
                logger.LogInformation("--run: collecting the edition {Edition}", e.Name);
                if (several)
                    Say(l["Web_ConsoleEdition", e.Name]);
            },
            outcome =>
            {
                var message = RunText.Describe(l, outcome);
                Say(message.Text);
                if (!string.IsNullOrWhiteSpace(message.Detail))
                    Say(message.Detail);
                foreach (var output in outcome.Outputs)
                {
                    if (output.Error is null)
                    {
                        logger.LogInformation("Output {Output}: {Path}", output.OutputId, output.Path);
                        Say(l["Web_ConsoleSaved", output.Path ?? ""]);
                    }
                    else
                    {
                        logger.LogError("Output {Output} failed: {Error}", output.OutputId, output.Error);
                    }
                }
            },
            cancel.Token);

        return CommandLineRun.Worst(outcomes, editions.Count) switch
        {
            CommandLineResult.Ok => ExitCodes.Ok,
            CommandLineResult.OutputFailed => ExitCodes.OutputFailed,
            _ => ExitCodes.RunFailed,
        };
    }

    /// <summary>Another copy holds the data folder: open its interface, or explain why there is none.</summary>
    private static int HandleSecondCopy(WebOptions options, PortableAppPaths paths, Microsoft.Extensions.Logging.ILogger logger)
    {
        var l = UiText.ForLanguage(PeekUiLanguage(paths.SettingsFile));
        if (options.RunOnce)
        {
            // The terminal gets the message below; the log keeps the record without repeating it there.
            logger.LogInformation("Another copy of Paper AI is running with the data folder {Data}; --run did nothing", paths.DataDirectory);
            Say(l["Web_ConsoleBusy"], error: true);
            return ExitCodes.AlreadyRunning;
        }

        if (InstanceLock.ReadAddress(paths.DataDirectory) is not { } address)
        {
            logger.LogInformation("A --run pass holds the data folder; the interface cannot start now");
            Say(l["Web_ConsoleBusyWithRun"], error: true);
            return ExitCodes.Ok;
        }

        logger.LogInformation("Paper AI is already running at {Address}", address);
        Say(l["Web_ConsoleAlreadyRunning", address]);
        if (options.OpenBrowser)
            Browser.TryOpen(address, logger);
        return ExitCodes.Ok;
    }

    /// <summary>The preferred port when it is free, otherwise one the system gives.</summary>
    private static int ChoosePort(int preferred)
    {
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, preferred);
            probe.Start();
            probe.Stop();
            return preferred;
        }
        catch (SocketException)
        {
            var any = new TcpListener(IPAddress.Loopback, 0);
            any.Start();
            var port = ((IPEndPoint)any.LocalEndpoint).Port;
            any.Stop();
            return port;
        }
    }

    /// <summary>
    /// The interface language from the settings file, read without the settings store: another copy owns the file,
    /// and the store would repair or rewrite it.
    /// </summary>
    private static string? PeekUiLanguage(string settingsFile)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(settingsFile),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return document.RootElement.TryGetProperty("general", out var general)
                   && general.TryGetProperty("uiLanguage", out var language)
                   && language.ValueKind == JsonValueKind.String
                ? language.GetString()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes a line for the user; the terminal may already be gone when the program is stopping.</summary>
    private static void Say(string line, bool error = false)
    {
        try
        {
            (error ? Console.Error : Console.Out).WriteLine(line);
        }
        catch (IOException)
        {
        }
    }
}
