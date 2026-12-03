using System.Globalization;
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
/// Application entry. Without arguments it opens the window; with <c>--run</c> it performs one pass with the
/// current settings, hands the issue to the outputs and exits (no window, no console; see the log).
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
    }

    private ServiceProvider? _services;
    private ILoggerFactory? _loggerFactory;
    private ILogger? _logger;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var runOnce = e.Args.Any(a => string.Equals(a, "--run", StringComparison.OrdinalIgnoreCase));
        var dataIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--data", StringComparison.OrdinalIgnoreCase));
        var dataOverride = dataIndex >= 0 && dataIndex + 1 < e.Args.Length ? e.Args[dataIndex + 1] : null;

        try
        {
            var paths = PortableAppPaths.Resolve(AppContext.BaseDirectory, dataOverride);
            paths.EnsureCreated();
            _loggerFactory = LogSetup.CreateLoggerFactory(paths.LogsDirectory);
            _logger = _loggerFactory.CreateLogger<App>();
            _logger.LogInformation("Paper AI {Version} starting{Mode}; data folder {Data}",
                typeof(App).Assembly.GetName().Version, runOnce ? " in --run mode" : "", paths.DataDirectory);
            DispatcherUnhandledException += OnUnhandledException;

            if (!IsWebView2Available(out var webViewError))
            {
                _logger.LogError("WebView2 Runtime is not available: {Error}", webViewError);
                if (!runOnce)
                    StartupErrors.ShowWebView2Missing();
                Shutdown(ExitCodes.StartupFailed);
                return;
            }

            _services = BuildServices(paths, _loggerFactory, Dispatcher);
            await _services.InitializePaperAiAsync(CancellationToken.None);
            ApplyUiCulture(_services.GetRequiredService<ISettingsStore>().Get().General.UiLanguage);

            if (runOnce)
            {
                Shutdown(await RunOnceAsync(_services, _logger));
                return;
            }

            var window = new MainWindow(_services);
            window.Closed += (_, _) => Shutdown(ExitCodes.Ok);
            window.Show();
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
        _services?.Dispose();
        _loggerFactory?.Dispose();
        base.OnExit(e);
    }

    internal static ServiceProvider BuildServices(IAppPaths paths, ILoggerFactory loggerFactory, Dispatcher dispatcher)
    {
        var services = new ServiceCollection();
        services.AddSingleton(loggerFactory);
        services.AddSingleton<ISecretStore>(new DpapiSecretStore(Path.Combine(paths.DataDirectory, "secrets.json")));
        services.AddSingleton<IIssuePrinter>(sp => new WebView2IssuePrinter(
            dispatcher, Path.Combine(paths.DataDirectory, "webview2"), sp.GetRequiredService<ILogger<WebView2IssuePrinter>>()));
        services.AddSingleton<IShellLauncher, WindowsShell>();
        services.AddSingleton<IIssuePreviewHost, VirtualHostPreview>();
        services.AddSingleton<ISourcePlugin, RssSourcePlugin>();
        services.AddPaperAiCore(paths);
        services.AddPaperAiUi();
        services.AddWpfBlazorWebView();
        return services.BuildServiceProvider();
    }

    private static async Task<int> RunOnceAsync(IServiceProvider services, ILogger logger)
    {
        var outcome = await services.GetRequiredService<RunService>().RunAsync(
            new RunOptions(RunTrigger.CommandLine), null, CancellationToken.None);
        foreach (var output in outcome.Outputs)
        {
            if (output.Error is null)
                logger.LogInformation("Output {Output}: {Path}", output.OutputId, output.Path);
            else
                logger.LogError("Output {Output} failed: {Error}", output.OutputId, output.Error);
        }

        return outcome.Status switch
        {
            RunStatus.Succeeded when outcome.Outputs.Any(o => o.Error is not null) => ExitCodes.OutputFailed,
            RunStatus.Succeeded or RunStatus.Empty => ExitCodes.Ok,
            _ => ExitCodes.RunFailed,
        };
    }

    /// <summary>Sets the interface language: a two-letter code from settings, or the system language when empty.</summary>
    internal static void ApplyUiCulture(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return;
        try
        {
            var culture = CultureInfo.GetCultureInfo(language);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
        }
        catch (CultureNotFoundException)
        {
        }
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
