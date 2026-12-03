using System.Runtime.InteropServices;
using System.Windows;
using H.NotifyIcon.Core;
using PaperAi.Core.Platform;

namespace PaperAi.App.Platform;

/// <summary>
/// The notification area icon: a native menu (open, collect now, latest issue, exit), a click opens the window,
/// and tray notifications, which Windows 10 and 11 show as regular notifications. With several editions "Collect now"
/// is a submenu of the editions. Create and use it on the interface thread.
/// </summary>
internal sealed partial class AppTrayIcon : IDisposable
{
    private const int SmCxSmIcon = 49;
    private readonly H.NotifyIcon.Core.TrayIcon _icon;
    private readonly PopupMenu _menu;
    private readonly System.Drawing.Icon _image;
    private readonly PopupMenuItem _open;
    private readonly PopupMenuItem _collect;
    private readonly PopupSubMenu _collectEdition;
    private readonly PopupMenuItem _latest;
    private readonly PopupMenuItem _exit;
    private readonly Action _onOpen;
    private readonly Action<string> _onCollect;
    private IReadOnlyList<(string Id, string Name)> _editions = [];
    private bool _running;
    private Action? _onNotificationClick;
    private string _toolTip = "Paper AI";

    /// <summary>Creates and shows the icon.</summary>
    /// <param name="identity">Distinguishes copies of the program (path and data folder); Windows remembers the icon by it.</param>
    /// <param name="open">Open the window.</param>
    /// <param name="collect">Collect the edition with the id now.</param>
    /// <param name="latest">Show the latest issue.</param>
    /// <param name="exit">Quit the program.</param>
    public AppTrayIcon(string identity, Action open, Action<string> collect, Action latest, Action exit)
    {
        _onOpen = open;
        _onCollect = collect;
        _image = LoadIcon();
        _open = new PopupMenuItem("Open", (_, _) => open());
        _collect = new PopupMenuItem("Collect now", (_, _) =>
        {
            if (_editions.Count > 0)
                collect(_editions[0].Id);
        });
        _collectEdition = new PopupSubMenu("Collect now") { Visible = false };
        _latest = new PopupMenuItem("Latest issue", (_, _) => latest());
        _exit = new PopupMenuItem("Exit", (_, _) => exit());

        _menu = new PopupMenu { Items = { _open, _collect, _collectEdition, _latest, new PopupMenuSeparator(), _exit } };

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
        _collectEdition.Text = collect;
        _latest.Text = latest;
        _exit.Text = exit;
    }

    /// <summary>The editions "Collect now" offers: one item for one edition, a submenu for several.</summary>
    public void SetEditions(IReadOnlyList<(string Id, string Name)> editions)
    {
        if (editions.SequenceEqual(_editions))
            return;
        _editions = editions.ToList();
        _collectEdition.Items.Clear();
        foreach (var (id, name) in _editions)
            _collectEdition.Items.Add(new PopupMenuItem(name, (_, _) => _onCollect(id)) { Enabled = !_running });
        var several = _editions.Count > 1;
        _collect.Visible = !several;
        _collectEdition.Visible = several;
    }

    /// <summary>While a run is in progress, "Collect now" is unavailable and the tooltip says so.</summary>
    public void SetRunning(bool running, string toolTip)
    {
        _running = running;
        _collect.Enabled = !running;
        foreach (var item in _collectEdition.Items.OfType<PopupMenuItem>())
            item.Enabled = !running;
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
