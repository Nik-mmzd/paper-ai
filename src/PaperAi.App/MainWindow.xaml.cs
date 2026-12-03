using System.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace PaperAi.App;

/// <summary>Main window hosting the Blazor interface.</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
        WebView.Services = services.BuildServiceProvider();
    }
}
