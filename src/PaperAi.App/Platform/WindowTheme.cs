using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace PaperAi.App.Platform;

/// <summary>
/// Keeps the system title bar in line with the Windows app theme (light/dark). The interface itself follows the
/// same setting through CSS <c>prefers-color-scheme</c>, which WebView2 takes from Windows.
/// </summary>
internal static partial class WindowTheme
{
    private const int WmSettingChange = 0x001A;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const uint SwpFrameChanged = 0x0020, SwpNoMove = 0x0002, SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    /// <summary>Background matching the interface's dark palette, shown while the page loads.</summary>
    public static readonly Color DarkBackground = Color.FromRgb(0x18, 0x19, 0x1B);

    /// <summary>Whether Windows asks apps to use the dark theme.</summary>
    public static bool IsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    /// <summary>Applies the theme now and whenever the user switches it in Windows settings.</summary>
    public static void Attach(Window window, Action<bool>? onChanged = null)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        Apply(window, hwnd, IsDark(), redraw: false);
        onChanged?.Invoke(IsDark());

        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WmSettingChange && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
            {
                var dark = IsDark();
                Apply(window, h, dark, redraw: true);
                onChanged?.Invoke(dark);
            }

            return IntPtr.Zero;
        });
    }

    private static void Apply(Window window, IntPtr hwnd, bool dark, bool redraw)
    {
        var value = dark ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref value, sizeof(int));

        window.Background = dark ? new SolidColorBrush(DarkBackground) : SystemColors.WindowBrush;

        // Windows 10 repaints the caption only when the frame changes.
        if (redraw)
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpFrameChanged | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
