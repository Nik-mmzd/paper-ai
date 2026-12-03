using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using PaperAi.App.Platform;
using PaperAi.Core.Platform;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Core.Updates;
using PaperAi.UI;
using PaperAi.UI.Resources;
using PaperAi.UI.Runs;

namespace PaperAi.App;

/// <summary>
/// The application in the background: the tray icon and its menu, the main window that is created on demand and
/// destroyed when closed (the program keeps running in the tray, which frees the interface's memory), system
/// notifications and the way out. The icon exists only while "stay in the tray" is on; without it closing the window
/// quits, and notifications become a flashing taskbar button. Lives on the interface thread; its public members may
/// be called from any thread.
/// </summary>
internal sealed class AppShell(Application app, Dispatcher dispatcher, string trayIdentity) : IAppWindow, INotifier, IDisposable
{
    private static readonly TimeSpan StopWaitLimit = TimeSpan.FromSeconds(15);

    private IServiceProvider? _services;
    private ILogger<AppShell>? _logger;
    private IStringLocalizer<Strings>? _l;
    private AppTrayIcon? _tray;
    private bool _trayFailed;
    private MainWindow? _window;
    private volatile bool _windowVisible;
    private bool _exiting;

    /// <inheritdoc />
    public bool IsVisible => _windowVisible;

    /// <summary>Whether the tray icon is shown; without it the program lives in its window.</summary>
    public bool HasTray => _tray is not null;

    /// <summary>Creates the tray icon (when it is on) and starts the schedule. Call once on the interface thread.</summary>
    public void Start(IServiceProvider services)
    {
        _services = services;
        _logger = services.GetRequiredService<ILogger<AppShell>>();
        _l = services.GetRequiredService<IStringLocalizer<Strings>>();
        try
        {
            WindowTheme.AllowDarkMenus();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not let menus follow the dark theme");
        }

        SyncTray();
        services.GetRequiredService<ISettingsStore>().Changed += (_, _) => dispatcher.BeginInvoke(SyncTray);
        services.GetRequiredService<RunCoordinator>().Changed += () => dispatcher.BeginInvoke(UpdateTray);

        services.GetRequiredService<BackgroundRuns>().Start();
        services.GetRequiredService<UpdateChecker>().Start();
    }

    /// <summary>Shows the window, creating it when needed, and brings it to the front.</summary>
    public void ShowWindow()
    {
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(ShowWindow);
            return;
        }

        if (_services is null || _exiting)
            return;
        if (_window is null)
            OpenWindow(minimized: false);
        else
        {
            // Asked for while it is still opening minimized: it should not minimize after all.
            _window.StartMinimized = false;
            if (_window.WindowState == WindowState.Minimized)
                _window.WindowState = WindowState.Normal;
            _window.Show();
            _window.Activate();
        }
    }

    /// <summary>
    /// Opens the window minimized, unless it is open already: a start with Windows without the tray icon must leave
    /// the program reachable. Call on the interface thread.
    /// </summary>
    public void ShowWindowMinimized()
    {
        if (_services is not null && !_exiting && _window is null)
            OpenWindow(minimized: true);
    }

    /// <inheritdoc />
    public void ShowIssue(long? issueId)
    {
        if (_services is null)
            return;
        _services.GetRequiredService<IssueNavigation>().Request(issueId);
        ShowWindow();
    }

    /// <inheritdoc />
    public void Notify(string title, string message, NotificationKind kind, Action? onClick)
    {
        dispatcher.BeginInvoke(() =>
        {
            if (_tray is null)
            {
                if (_window is { IsActive: false } window)
                {
                    _logger?.LogInformation("No tray icon; flashing the taskbar button instead of the notification \"{Title}\"", title);
                    WindowFlash.Flash(window);
                }

                return;
            }

            try
            {
                _tray.Notify(title, message, kind, onClick is null ? null : () =>
                {
                    _logger?.LogInformation("Notification clicked: {Title}", title);
                    dispatcher.BeginInvoke(onClick);
                });
            }
            catch (Exception e)
            {
                _logger?.LogWarning(e, "Could not show a notification");
            }
        });
    }

    /// <inheritdoc />
    public void Exit() => dispatcher.BeginInvoke(() => _ = ExitAsync());

    /// <summary>
    /// Quits the program: asks first when a run is in progress, stops it (its posts stay queued), stores the
    /// schedule state and shuts down.
    /// </summary>
    public async Task ExitAsync()
    {
        if (_exiting || _services is null || _l is null)
            return;
        var runs = _services.GetRequiredService<RunCoordinator>();
        if (runs.IsRunning)
        {
            var answer = MessageBox.Show(_l["Tray_ExitRunning"], "Paper AI", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        _exiting = true;
        _logger?.LogInformation("Exit requested");
        _window?.Close();
        runs.Cancel();
        await Task.WhenAny(runs.WhenIdleAsync(), Task.Delay(StopWaitLimit));
        await StopBackgroundAsync();
        app.Shutdown(App.ExitCodes.Ok);
    }

    /// <summary>Stores the schedule state; safe to call more than once and from <c>OnExit</c>.</summary>
    public Task StopBackgroundAsync() =>
        _services is null
            ? Task.CompletedTask
            : Task.Run(() => Task.WhenAll(
                _services.GetRequiredService<BackgroundRuns>().StopAsync(),
                _services.GetRequiredService<UpdateChecker>().StopAsync()));

    /// <inheritdoc />
    public void Dispose()
    {
        _tray?.Dispose();
        _tray = null;
    }

    private void TrackVisibility(Window window) =>
        _windowVisible = window.IsVisible && window.WindowState != WindowState.Minimized;

    /// <summary>Without the tray icon closing the window quits the program; a running collection asks first.</summary>
    private void OnWindowClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || _services is null)
            return;
        if (_tray is not null && _services.GetRequiredService<ISettingsStore>().Get().General.CloseToTray)
            return;

        // Quitting closes the window itself, and a window cannot be closed again while it is closing. If the user
        // keeps a running collection, the window stays open.
        e.Cancel = true;
        _logger?.LogInformation("Main window closed without the tray icon; quitting");
        dispatcher.BeginInvoke(() => _ = ExitAsync());
    }

    private void OnWindowClosed(MainWindow window)
    {
        if (!ReferenceEquals(_window, window))
            return;
        _window = null;
        _windowVisible = false;
        if (_exiting)
            return;
        if (_tray is null)
        {
            _ = ExitAsync();
            return;
        }

        _logger?.LogInformation("Main window closed; staying in the tray");
        _ = ShowTrayHintOnceAsync();
    }

    /// <summary>The first time the window is closed, tells that the program is still here.</summary>
    private async Task ShowTrayHintOnceAsync()
    {
        try
        {
            var state = _services!.GetRequiredService<AppStateRepository>();
            if (await state.GetAsync(AppStateRepository.TrayHintShown, CancellationToken.None) is not null)
                return;
            await state.SetAsync(AppStateRepository.TrayHintShown, "1", CancellationToken.None);
            Notify(_l!["Tray_HintTitle"], _l["Tray_Hint"], NotificationKind.Info, null);
        }
        catch (Exception e)
        {
            _logger?.LogWarning(e, "Could not show the tray hint");
        }
    }

    private void CollectNow(string editionId)
    {
        if (_services is null)
            return;
        if (!_services.GetRequiredService<BackgroundRuns>().CollectNow(editionId))
            ShowWindow();
        else
            _logger?.LogInformation("Collection of the edition {EditionId} started from the tray", editionId);
    }

    /// <summary>The latest issue of any edition.</summary>
    private async void ShowLatestIssue()
    {
        try
        {
            var latest = (await _services!.GetRequiredService<IssueRepository>().ListAsync(null, 1, CancellationToken.None)).FirstOrDefault();
            _logger?.LogInformation("Latest issue requested from the tray: {IssueId}", latest?.Id);
            ShowIssue(latest?.Id);
        }
        catch (Exception e)
        {
            _logger?.LogError(e, "Could not open the latest issue");
            ShowWindow();
        }
    }

    private void OpenWindow(bool minimized)
    {
        _logger?.LogInformation(minimized ? "Opening the main window minimized" : "Opening the main window");
        var window = new MainWindow(_services!) { StartMinimized = minimized, ShowActivated = !minimized };

        window.IsVisibleChanged += (_, _) => TrackVisibility(window);
        window.StateChanged += (_, _) => TrackVisibility(window);
        window.Closing += (_, e) => OnWindowClosing(e);
        window.Closed += (_, _) => OnWindowClosed(window);
        _window = window;
        window.Show();
    }

    /// <summary>Creates or removes the tray icon to follow "stay in the tray"; a failed icon is not retried.</summary>
    private void SyncTray()
    {
        if (_services is null || _exiting)
            return;
        var wanted = _services.GetRequiredService<ISettingsStore>().Get().General.CloseToTray;
        if (wanted && _tray is null && !_trayFailed)
        {
            try
            {
                _tray = new AppTrayIcon(trayIdentity, () => ShowWindow(), CollectNow, ShowLatestIssue, () => _ = ExitAsync());
                _logger?.LogInformation("Tray icon created");
            }
            catch (Exception e)
            {
                // Without the icon the program could not be reached after closing the window, so closing it will exit.
                _logger?.LogError(e, "Could not create the tray icon");
                _trayFailed = true;
            }
        }
        else if (!wanted && _tray is not null)
        {
            _tray.Dispose();
            _tray = null;
            _logger?.LogInformation("Tray icon removed: staying in the tray is off");
        }

        // The editions change only with the settings; progress reports update the rest.
        _tray?.SetEditions(_services.GetRequiredService<ISettingsStore>().Get().Editions.Select(e => (e.Id, e.Name)).ToList());
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (_tray is null || _l is null || _services is null)
            return;
        try
        {
            _tray.SetTexts(_l["Tray_Open"], _l["Tray_CollectNow"], _l["Tray_LastIssue"], _l["Tray_Exit"]);
            var running = _services.GetRequiredService<RunCoordinator>().IsRunning;
            _tray.SetRunning(running, running ? _l["Tray_Running"] : "Paper AI");
        }
        catch (Exception e)
        {
            _logger?.LogWarning(e, "Could not update the tray icon");
        }
    }
}
