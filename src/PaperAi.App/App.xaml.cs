using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using PaperAi.App.Platform;
using PaperAi.Core;
using PaperAi.Core.Logging;
using PaperAi.Core.Output;
using PaperAi.Core.Paths;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Platform;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Plugins;
using PaperAi.Sources.Rss;
using PaperAi.UI;

namespace PaperAi.App;

/// <summary>
/// Application entry. Without arguments it opens the window and puts its icon into the tray; closing the window
/// keeps the program (and its schedule) running in the tray. With the tray turned off there is no icon and closing the
/// window quits. <c>--autostart</c> (a start with Windows) only puts the icon into the tray, or opens the window
/// minimized when the tray is off. <c>--run</c> performs one pass with the current settings, hands the issue to the outputs and
/// exits (no window, no console; see the log). One copy runs per data folder; starting another one shows the window
/// of the running copy.
/// </summary>
public partial class App : Application
{
    /// <summary>Exit codes of <c>--run</c>.</summary>
    public static class ExitCodes
    {
        public const int Ok = 0;
        public const int RunFailed = 1;
        public const int OutputFailed = 2;
        public const int StartupFailed = 3;

        /// <summary>Another copy of Paper AI is running with the same data folder.</summary>
        public const int AlreadyRunning = 4;
    }

    private ServiceProvider? _services;
    private ILoggerFactory? _loggerFactory;
    private ILogger? _logger;
    private SingleInstance? _instance;
    private AppShell? _shell;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var runOnce = HasFlag(e.Args, "--run");
        var autostart = HasFlag(e.Args, RegistryAutostart.Flag);
        var dataOverride = OptionValue(e.Args, "--data");
        var edition = OptionValue(e.Args, "--edition");

        try
        {
            var paths = PortableAppPaths.Resolve(AppContext.BaseDirectory, dataOverride);
            paths.EnsureCreated();
            _loggerFactory = LogSetup.CreateLoggerFactory(paths.LogsDirectory);
            _logger = _loggerFactory.CreateLogger<App>();

            _instance = SingleInstance.TryAcquire(paths.DataDirectory);
            if (_instance is null)
            {
                HandleSecondCopy(runOnce, autostart, paths.DataDirectory);
                return;
            }

            _logger.LogInformation("Paper AI {Version} starting{Mode}; data folder {Data}",
                typeof(App).Assembly.GetName().Version, runOnce ? " in --run mode" : autostart ? " with Windows" : "", paths.DataDirectory);
            DispatcherUnhandledException += OnUnhandledException;

            if (!IsWebView2Available(out var webViewError))
            {
                _logger.LogError("WebView2 Runtime is not available: {Error}", webViewError);
                if (!runOnce)
                    StartupErrors.ShowWebView2Missing();
                Shutdown(ExitCodes.StartupFailed);
                return;
            }

            var executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PaperAi.exe");
            _shell = new AppShell(this, Dispatcher, $"{executable}|{paths.DataDirectory}");
            _services = BuildServices(paths, _loggerFactory, Dispatcher, _shell, new RegistryAutostart(executable, dataOverride));
            await _services.InitializePaperAiAsync(CancellationToken.None);
            UiCulture.Apply(_services.GetRequiredService<ISettingsStore>().Get().General.UiLanguage);

            if (runOnce)
            {
                Shutdown(await RunOnceAsync(_services, _logger, edition));
                return;
            }

            _logger.LogInformation("Storage ready; starting the tray and the schedule");
            _shell.Start(_services);
            _instance.ListenForShowRequests(() =>
            {
                _logger.LogInformation("Another start asked for the window");
                _shell.ShowWindow();
            });
            if (!autostart)
                _shell.ShowWindow();
            else if (!_shell.HasTray)
                _shell.ShowWindowMinimized();
        }
        catch (Exception ex)
        {
            _logger?.LogCritical(ex, "Startup failed");
            if (!runOnce)
                MessageBox.Show(ex.Message, "Paper AI", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(ExitCodes.StartupFailed);
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.LogInformation("Exiting with code {Code}", e.ApplicationExitCode);
        try
        {
            // Also covers logoff and shutdown of Windows, when the tray menu is not used.
            _shell?.StopBackgroundAsync().Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not stop the background work cleanly");
        }

        _shell?.Dispose();
        _services?.Dispose();
        _instance?.Dispose();
        _loggerFactory?.Dispose();
        base.OnExit(e);
    }

    internal static ServiceProvider BuildServices(
        IAppPaths paths, ILoggerFactory loggerFactory, Dispatcher dispatcher, AppShell? shell = null, IAutostart? autostart = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(loggerFactory);
        services.AddSingleton<ISecretStore>(new DpapiSecretStore(Path.Combine(paths.DataDirectory, "secrets.json")));
        services.AddSingleton<IIssuePrinter>(sp => new WebView2IssuePrinter(
            dispatcher, Path.Combine(paths.DataDirectory, "webview2"), sp.GetRequiredService<ILogger<WebView2IssuePrinter>>()));
        services.AddSingleton<IShellLauncher, WindowsShell>();
        services.AddSingleton<IIssuePreviewHost>(new RenderFolderPreview(paths, RenderHost.BaseUrl));
        if (shell is not null)
        {
            services.AddSingleton<IAppWindow>(shell);
            services.AddSingleton<INotifier>(shell);
        }

        if (autostart is not null)
            services.AddSingleton(autostart);
        services.AddSingleton<IPlugin, RssSourcePlugin>();
        services.AddPaperAiCore(paths);
        services.AddPaperAiUi();
        services.AddWpfBlazorWebView();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// One pass of the edition named by <c>--edition</c>, or of every edition one after another; the exit code is the
    /// worst of them.
    /// </summary>
    private static async Task<int> RunOnceAsync(IServiceProvider services, ILogger logger, string? edition)
    {
        IReadOnlyList<Edition> editions;
        try
        {
            editions = CommandLineRun.Select(services.GetRequiredService<ISettingsStore>().Get(), edition);
        }
        catch (KeyNotFoundException e)
        {
            logger.LogError("{Error}", e.Message);
            return ExitCodes.StartupFailed;
        }

        var outcomes = await CommandLineRun.RunAsync(services.GetRequiredService<RunService>(), editions,
            e => logger.LogInformation("--run: collecting the edition {Edition}", e.Name),
            outcome =>
            {
                foreach (var output in outcome.Outputs)
                {
                    if (output.Error is null)
                        logger.LogInformation("Output {Output}: {Path}", output.OutputId, output.Path);
                    else
                        logger.LogError("Output {Output} failed: {Error}", output.OutputId, output.Error);
                }
            },
            CancellationToken.None);

        return CommandLineRun.Worst(outcomes, editions.Count) switch
        {
            CommandLineResult.Ok => ExitCodes.Ok,
            CommandLineResult.OutputFailed => ExitCodes.OutputFailed,
            _ => ExitCodes.RunFailed,
        };
    }

    /// <summary>Another copy holds the data folder: show its window, or explain why there is none.</summary>
    private void HandleSecondCopy(bool runOnce, bool autostart, string dataDirectory)
    {
        if (runOnce)
        {
            _logger?.LogError("Another copy of Paper AI is running with the data folder {Data}; --run did nothing", dataDirectory);
            Shutdown(ExitCodes.AlreadyRunning);
            return;
        }

        if (autostart)
        {
            _logger?.LogInformation("Paper AI is already running; the start with Windows did nothing");
        }
        else if (SingleInstance.SignalRunningWindow(dataDirectory))
        {
            _logger?.LogInformation("Paper AI is already running; asked it to show the window");
        }
        else
        {
            _logger?.LogInformation("A --run pass holds the data folder; the window cannot open now");
            StartupErrors.ShowBusyWithRun();
        }

        Shutdown(ExitCodes.Ok);
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    /// <summary>The value after <paramref name="option"/>, or <c>null</c>.</summary>
    private static string? OptionValue(string[] args, string option)
    {
        var index = Array.FindIndex(args, a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static bool IsWebView2Available(out string? error)
    {
        try
        {
            error = null;
            return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or FileNotFoundException or DllNotFoundException)
        {
            error = e.Message;
            return false;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled exception in the interface");
        e.Handled = true;
    }
}
