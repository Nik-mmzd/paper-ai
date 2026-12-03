using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
        // Paint the right background from the very first frame (no white flash in dark mode).
        ApplySplashTheme(WindowTheme.IsDark());
        WebView.Services = services;
        WebView.BlazorWebViewInitializing += (_, e) =>
        {
            services.GetRequiredService<ILogger<MainWindow>>().LogInformation("Creating the interface WebView2");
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
            _services.GetRequiredService<ILogger<MainWindow>>().LogInformation("Interface WebView2 ready");
#if !DEBUG
            e.WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif
        };
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Stay invisible until the first frame (the splash) is drawn; the timer is a safety net.
        WindowTheme.SetCloaked(this, true);
        var reveal = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Reveal()
        {
            reveal.Stop();
            WindowTheme.SetCloaked(this, false);
        }

        reveal.Tick += (_, _) => Reveal();
        ContentRendered += (_, _) => Reveal();
        reveal.Start();

        WindowTheme.Attach(this, dark =>
        {
            ApplySplashTheme(dark);
            ApplyWebViewBackground(dark);
        });
    }

    /// <summary>
    /// WPF does not dispose controls of a closed window. The interface must go with it: otherwise its components
    /// stay subscribed to application services and its WebView2 keeps the memory the tray mode should free.
    /// </summary>
    protected override async void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        try
        {
            await WebView.DisposeAsync();
        }
        catch (Exception ex)
        {
            _services.GetRequiredService<ILogger<MainWindow>>().LogWarning(ex, "Could not dispose the interface WebView2");
        }
    }

    private void ApplySplashTheme(bool dark)
    {
        Background = new System.Windows.Media.SolidColorBrush(dark ? WindowTheme.DarkBackground : WindowTheme.LightBackground);
        SplashProgress.Foreground = new System.Windows.Media.SolidColorBrush(WindowTheme.Accent(dark));
        SplashProgress.Background = System.Windows.Media.Brushes.Transparent;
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
            var c = dark ? WindowTheme.DarkBackground : WindowTheme.LightBackground;
            control.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
        }
    }
}
