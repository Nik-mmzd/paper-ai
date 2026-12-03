using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using PaperAi.App.Platform;
using PaperAi.Core.Paths;

namespace PaperAi.App;

/// <summary>Main window hosting the Blazor interface.</summary>
public partial class MainWindow : Window
{
    private readonly IServiceProvider _services;

    /// <summary>Creates the window with the application services.</summary>
    public MainWindow(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        WebView.Services = services;
        WebView.BlazorWebViewInitializing += (_, e) =>
        {
            var paths = services.GetRequiredService<IAppPaths>();
            e.UserDataFolder = Path.Combine(paths.DataDirectory, "webview2-ui");
        };
        WebView.BlazorWebViewInitialized += (_, e) =>
        {
            var paths = _services.GetRequiredService<IAppPaths>();
            Directory.CreateDirectory(paths.RenderDirectory);
            e.WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                VirtualHostPreview.HostName, paths.RenderDirectory, CoreWebView2HostResourceAccessKind.Allow);
            e.WebView.CoreWebView2.FrameNavigationStarting += OnFrameNavigationStarting;
            ApplyWebViewBackground(WindowTheme.IsDark());
#if !DEBUG
            e.WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif
        };
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowTheme.Attach(this, ApplyWebViewBackground);
    }

    /// <summary>
    /// Links inside the issue preview (sources) open in the default browser instead of replacing the preview.
    /// </summary>
    private static void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.Equals(uri.Host, VirtualHostPreview.HostName, StringComparison.OrdinalIgnoreCase))
            return;

        e.Cancel = true;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Avoids a white flash in dark mode while the page loads or reloads.</summary>
    private void ApplyWebViewBackground(bool dark)
    {
        if (WebView.WebView is { } control)
        {
            var c = dark ? WindowTheme.DarkBackground : System.Windows.Media.Colors.White;
            control.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
        }
    }
}
