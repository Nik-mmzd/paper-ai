using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using PaperAi.Core.Output;

namespace PaperAi.App.Platform;

/// <summary>
/// Prints rendered issues to PDF with a hidden WebView2 that works without any visible window.
/// The issue is loaded from a file (NavigateToString has a size limit), then the printer waits for
/// navigation and for <c>document.fonts.ready</c>.
/// </summary>
public sealed class WebView2IssuePrinter(Dispatcher dispatcher, string userDataFolder, ILogger<WebView2IssuePrinter> logger)
    : IIssuePrinter, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private Window? _host;

    /// <inheritdoc />
    public async Task PrintToPdfAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            await dispatcher.InvokeAsync(() => PrintOnUiThreadAsync(htmlPath, pdfPath, paperSize, timeout.Token)).Task.Unwrap();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task PrintOnUiThreadAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct)
    {
        var core = await EnsureWebViewAsync();

        var navigated = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e) => navigated.TrySetResult(e);
        core.NavigationCompleted += OnCompleted;
        try
        {
            core.Navigate(new Uri(Path.GetFullPath(htmlPath)).AbsoluteUri);
            using (ct.Register(() => navigated.TrySetCanceled(ct)))
            {
                var result = await navigated.Task;
                if (!result.IsSuccess)
                    throw new InvalidOperationException($"Could not open the rendered issue ({result.WebErrorStatus}).");
            }
        }
        finally
        {
            core.NavigationCompleted -= OnCompleted;
        }

        // Fonts load asynchronously; printing before they are ready falls back to system fonts.
        await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
        {
            expression = "document.fonts.ready.then(() => document.fonts.size)",
            awaitPromise = true,
            returnByValue = true,
        }));
        ct.ThrowIfCancellationRequested();

        var (width, height) = PaperInches(paperSize);
        var settings = _environment!.CreatePrintSettings();
        settings.Orientation = CoreWebView2PrintOrientation.Portrait;
        settings.PageWidth = width;
        settings.PageHeight = height;
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.ShouldPrintSelectionOnly = false;
        settings.ScaleFactor = 1;

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pdfPath))!);
        var ok = await core.PrintToPdfAsync(Path.GetFullPath(pdfPath), settings);
        if (!ok)
            throw new InvalidOperationException("WebView2 could not save the PDF.");
        logger.LogInformation("Printed {Html} to {Pdf}", htmlPath, pdfPath);

        // Free the page; keep the browser process for the next issue.
        core.Navigate("about:blank");
    }

    private async Task<CoreWebView2> EnsureWebViewAsync()
    {
        if (_controller is not null)
            return _controller.CoreWebView2;

        _environment ??= await CoreWebView2Environment.CreateAsync(null, userDataFolder);

        // A never-shown window gives the controller a parent HWND; it works with the main window closed.
        _host = new Window
        {
            Width = 1,
            Height = 1,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Title = "Paper AI printer",
        };
        var hwnd = new WindowInteropHelper(_host).EnsureHandle();
        _controller = await _environment.CreateCoreWebView2ControllerAsync(hwnd);
        _controller.IsVisible = false;
        var core = _controller.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsScriptEnabled = true;
        return core;
    }

    /// <summary>Paper size in inches; unknown names fall back to A4.</summary>
    internal static (double Width, double Height) PaperInches(string paperSize) => paperSize.ToUpperInvariant() switch
    {
        "A5" => (148 / 25.4, 210 / 25.4),
        "LETTER" => (8.5, 11),
        _ => (210 / 25.4, 297 / 25.4),
    };

    /// <inheritdoc />
    public void Dispose()
    {
        dispatcher.Invoke(() =>
        {
            _controller?.Close();
            _host?.Close();
        });
    }
}
