using System.Windows;

namespace PaperAi.App;

/// <summary>Application entry point.</summary>
public partial class App : Application
{
    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        window.Closed += (_, _) => Shutdown();
        window.Show();
    }
}
