using System.Diagnostics;
using System.Globalization;
using System.Windows;

namespace PaperAi.App;

/// <summary>Messages shown before the main window can exist. Kept minimal and bilingual on purpose.</summary>
internal static class StartupErrors
{
    private const string DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

    public static void ShowWebView2Missing()
    {
        var ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        var text = ru
            ? "Для работы Paper AI нужен компонент Microsoft Edge WebView2 Runtime, а он не установлен.\n\nОткрыть страницу загрузки?"
            : "Paper AI needs Microsoft Edge WebView2 Runtime, which is not installed.\n\nOpen the download page?";
        if (MessageBox.Show(text, "Paper AI", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            Process.Start(new ProcessStartInfo(DownloadUrl) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>A collection started with <c>--run</c> (for example by Task Scheduler) holds the data folder.</summary>
    public static void ShowBusyWithRun()
    {
        var ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        var text = ru
            ? "Paper AI сейчас собирает выпуск без окна (запуск с ключом --run). Откройте программу, когда сбор закончится."
            : "Paper AI is collecting an issue without a window (started with --run). Open it again when the collection is over.";
        MessageBox.Show(text, "Paper AI", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
