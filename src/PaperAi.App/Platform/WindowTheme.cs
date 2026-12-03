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
    private const int DwmwaCloak = 13;
    private const uint SwpFrameChanged = 0x0020, SwpNoMove = 0x0002, SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    /// <summary>Background matching the interface's dark palette, shown while the page loads.</summary>
    public static readonly Color DarkBackground = Color.FromRgb(0x18, 0x19, 0x1B);

    /// <summary>Background matching the interface's light palette.</summary>
    public static readonly Color LightBackground = Color.FromRgb(0xF4, 0xF3, 0xEF);

    /// <summary>Accent colour of the interface for the given theme.</summary>
    public static Color Accent(bool dark) => dark ? Color.FromRgb(0x7E, 0xAA, 0xDB) : Color.FromRgb(0x2F, 0x5F, 0x8F);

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

        window.Background = new SolidColorBrush(dark ? DarkBackground : LightBackground);

        // Windows 10 repaints the caption only when the frame changes.
        if (redraw)
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpFrameChanged | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>
    /// Hides the window from the screen while it keeps rendering (DWM cloaking), so the user never sees the blank
    /// frame before WPF draws the first one.
    /// </summary>
    public static void SetCloaked(Window window, bool cloaked)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;
        var value = cloaked ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref value, sizeof(int));
    }

    private static IntPtr _flushMenuThemes;

    /// <summary>
    /// Lets native menus of the process (the tray menu) follow the dark app theme of Windows. Uses the undocumented
    /// uxtheme exports #135 (<c>SetPreferredAppMode</c>; <c>AllowDarkModeForApp</c> on 1809) and #136
    /// (<c>FlushMenuThemes</c>), as many desktop programs do; does nothing where they are missing.
    /// </summary>
    public static unsafe void AllowDarkMenus()
    {
        if (Environment.OSVersion.Version.Build < 17763 || !NativeLibrary.TryLoad("uxtheme.dll", out var uxtheme))
            return;
        var setPreferredAppMode = GetProcAddress(uxtheme, 135);
        if (setPreferredAppMode == IntPtr.Zero)
            return;
        const int allowDark = 1;
        _ = ((delegate* unmanaged[Stdcall]<int, int>)setPreferredAppMode)(allowDark);
        _flushMenuThemes = GetProcAddress(uxtheme, 136);
        FlushMenuThemes();
    }

    /// <summary>Makes the next menu pick up a theme switch made in Windows settings.</summary>
    public static unsafe void FlushMenuThemes()
    {
        if (_flushMenuThemes != IntPtr.Zero)
            ((delegate* unmanaged[Stdcall]<void>)_flushMenuThemes)();
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetProcAddress(IntPtr module, nint ordinal);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
