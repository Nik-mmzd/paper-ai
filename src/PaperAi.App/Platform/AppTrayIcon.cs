using System.Runtime.InteropServices;
using System.Windows;
using H.NotifyIcon.Core;
using PaperAi.Core.Platform;

namespace PaperAi.App.Platform;

/// <summary>
/// The notification area icon: a native menu (open, collect now, latest issue, exit), a click opens the window,
/// and tray notifications, which Windows 10 and 11 show as regular notifications. Create and use it on the
/// interface thread.
/// </summary>
internal sealed partial class AppTrayIcon : IDisposable
{
    private const int SmCxSmIcon = 49;
    private readonly H.NotifyIcon.Core.TrayIcon _icon;
    private readonly PopupMenu _menu;
    private readonly System.Drawing.Icon _image;
    private readonly PopupMenuItem _open;
    private readonly PopupMenuItem _collect;
    private readonly PopupMenuItem _latest;
    private readonly PopupMenuItem _exit;
    private readonly Action _onOpen;
    private Action? _onNotificationClick;
    private string _toolTip = "Paper AI";

    /// <summary>Creates and shows the icon.</summary>
    /// <param name="identity">Distinguishes copies of the program (path and data folder); Windows remembers the icon by it.</param>
    /// <param name="open">Open the window.</param>
    /// <param name="collect">Collect now.</param>
    /// <param name="latest">Show the latest issue.</param>
    /// <param name="exit">Quit the program.</param>
    public AppTrayIcon(string identity, Action open, Action collect, Action latest, Action exit)
    {
        _onOpen = open;
        _image = LoadIcon();
        _open = new PopupMenuItem("Open", (_, _) => open());
        _collect = new PopupMenuItem("Collect now", (_, _) => collect());
        _latest = new PopupMenuItem("Latest issue", (_, _) => latest());
        _exit = new PopupMenuItem("Exit", (_, _) => exit());

        _menu = new PopupMenu { Items = { _open, _collect, _latest, new PopupMenuSeparator(), _exit } };

        // The plain icon, created on this thread: its message window is pumped by the WPF dispatcher, so events
        // arrive on the interface thread. Throws when Windows refuses the icon.
        _icon = new H.NotifyIcon.Core.TrayIcon(H.NotifyIcon.Core.TrayIcon.CreateUniqueGuidFromString(identity))
        {
            Icon = _image.Handle,
            ToolTip = "Paper AI",
        };
        _icon.Create();
        _icon.MessageWindow.MouseEventReceived += OnMouseEvent;
    }

    /// <summary>Menu texts in the interface language.</summary>
    public void SetTexts(string open, string collect, string latest, string exit)
    {
        _open.Text = open;
        _collect.Text = collect;
        _latest.Text = latest;
        _exit.Text = exit;
    }

    /// <summary>While a run is in progress, "Collect now" is unavailable and the tooltip says so.</summary>
    public void SetRunning(bool running, string toolTip)
    {
        _collect.Enabled = !running;
        // Progress reports come often; touch the shell only when the text changes.
        if (toolTip == _toolTip)
            return;
        _toolTip = toolTip;
        _icon.UpdateToolTip(toolTip);
    }

    /// <summary>Shows a notification; <paramref name="onClick"/> runs when the user clicks it.</summary>
    public void Notify(string title, string message, NotificationKind kind, Action? onClick)
    {
        _onNotificationClick = onClick;
        _icon.ShowNotification(title, message, kind switch
        {
            NotificationKind.Warning => NotificationIcon.Warning,
            NotificationKind.Error => NotificationIcon.Error,
            _ => NotificationIcon.Info,
        });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _icon.MessageWindow.MouseEventReceived -= OnMouseEvent;
        _icon.Dispose();
        _image.Dispose();
    }

    private void OnMouseEvent(object? sender, MessageWindow.MouseEventReceivedEventArgs e)
    {
        switch (e.MouseEvent)
        {
            case MouseEvent.IconLeftMouseUp:
                _onOpen();
                break;
            case MouseEvent.IconRightMouseUp:
                ShowMenu();
                break;
            case MouseEvent.BalloonToolTipClicked:
                var click = _onNotificationClick;
                _onNotificationClick = null;
                click?.Invoke();
                break;
        }
    }

    private void ShowMenu()
    {
        WindowTheme.FlushMenuThemes();
        // Without the foreground the menu does not close when the user clicks elsewhere.
        _ = SetForegroundWindow(_icon.WindowHandle);
        _ = GetCursorPos(out var point);
        _menu.Show(_icon.WindowHandle, point.X, point.Y);
    }

    /// <summary>The application icon at the size of small icons for the current scaling.</summary>
    private static System.Drawing.Icon LoadIcon()
    {
        var size = GetSystemMetrics(SmCxSmIcon);
        if (size <= 0)
            size = 16;
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/paperai.ico"))
                       ?? throw new InvalidOperationException("The application icon resource is missing.");
        using var stream = resource.Stream;
        return new System.Drawing.Icon(stream, size, size);
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
