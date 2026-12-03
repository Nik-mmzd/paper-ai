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
#if !DEBUG
            e.WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif
        };
    }
}
