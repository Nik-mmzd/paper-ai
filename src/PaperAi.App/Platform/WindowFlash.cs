using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PaperAi.App.Platform;

/// <summary>The standard Windows way to ask for attention without a tray icon: a flashing taskbar button.</summary>
internal static partial class WindowFlash
{
    private const uint FlashTray = 0x2;
    private const uint FlashUntilForeground = 0xC;

    /// <summary>Flashes the window's taskbar button until the window comes to the foreground.</summary>
    public static void Flash(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Window = handle,
            Flags = FlashTray | FlashUntilForeground,
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashInfo info);
}
