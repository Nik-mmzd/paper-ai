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
/// Prints rendered issues to PDF and to printers with a hidden WebView2 that works without any visible window.
/// The issue is loaded from a file (NavigateToString has a size limit), then the printer waits for
/// navigation and for <c>document.fonts.ready</c>.
/// </summary>
public sealed class WebView2IssuePrinter(Dispatcher dispatcher, string userDataFolder, ILogger<WebView2IssuePrinter> logger)
    : IIssuePrinter, IDisposable
{
    private static readonly TimeSpan PdfTimeout = TimeSpan.FromMinutes(2);

    // A printer may take a while to accept a large job.
    private static readonly TimeSpan PrintTimeout = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private Window? _host;

    /// <inheritdoc />
    public Task PrintToPdfAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct) =>
        OnUiThreadAsync(PdfTimeout, async token =>
        {
            var core = await OpenAsync(htmlPath, token);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pdfPath))!);
                var ok = await core.PrintToPdfAsync(Path.GetFullPath(pdfPath), CreateSettings(paperSize));
                if (!ok)
                    throw new InvalidOperationException("WebView2 could not save the PDF.");
                logger.LogInformation("Printed {Html} to {Pdf}", htmlPath, pdfPath);
                return true;
            }
            finally
            {
                Release(core);
            }
        }, ct);

    /// <inheritdoc />
    public async Task<PrintResult> PrintAsync(string htmlPath, PrintRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Printer queries can be slow (network printers); keep them off the interface thread.
        var printers = await Task.Run(WindowsPrinters.List, ct);
        var name = string.IsNullOrWhiteSpace(request.PrinterName) ? printers.DefaultName : request.PrinterName.Trim();
        if (string.IsNullOrEmpty(name))
            throw new PrinterUnavailableException("");
        name = printers.Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
               ?? throw new PrinterUnavailableException(name);
        var (widthMm, heightMm) = PaperMillimetres(request.PaperSize);
        var defaultPaperFits = await Task.Run(() => WindowsPrinters.DefaultPaperIs(name, widthMm, heightMm), ct);

        return await OnUiThreadAsync(PrintTimeout, async token =>
        {
            var core = await OpenAsync(htmlPath, token);
            try
            {
                // Count pages with the same layout the printer gets.
                int pages;
                using (var stream = await core.PrintToPdfStreamAsync(CreateSettings(request.PaperSize)))
                using (var buffer = new MemoryStream())
                {
                    await stream.CopyToAsync(buffer, token);
                    pages = PdfPageCounter.Count(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
                }

                if (request.MaxPages is { } max && pages > max)
                {
                    logger.LogWarning("Issue {Html} has {Pages} pages, more than the print limit {Max}; not printed", htmlPath, pages, max);
                    return new PrintResult(false, pages, name);
                }

                token.ThrowIfCancellationRequested();
                var settings = CreateSettings(request.PaperSize);
                settings.PrinterName = name;
                settings.Copies = Math.Clamp(request.Copies, 1, 99);
                settings.Duplex = request.TwoSided ? CoreWebView2PrintDuplex.TwoSidedLongEdge : CoreWebView2PrintDuplex.OneSided;
                // The printer's own paper when it is the right size; otherwise ask for the issue's size.
                settings.MediaSize = defaultPaperFits ? CoreWebView2PrintMediaSize.Default : CoreWebView2PrintMediaSize.Custom;
                // No retry on errors: a printer that asks for a file name (Microsoft Print to PDF) reports a
                // cancelled dialog as an error, and a retry would ask again.
                var status = await core.PrintAsync(settings);
                switch (status)
                {
                    case CoreWebView2PrintStatus.Succeeded:
                        logger.LogInformation("Printed {Html} on {Printer}: {Pages} pages, {Copies} copies, two-sided {TwoSided}, paper {Paper}",
                            htmlPath, name, pages, settings.Copies, request.TwoSided, defaultPaperFits ? "printer default" : request.PaperSize);
                        return new PrintResult(true, pages, name);
                    case CoreWebView2PrintStatus.PrinterUnavailable:
                        throw new PrinterUnavailableException(name);
                    default:
                        throw new InvalidOperationException($"The printer \"{name}\" reported an error.");
                }
            }
            finally
            {
                Release(core);
            }
        }, ct);
    }

    /// <inheritdoc />
    public Task<PrinterList> GetPrintersAsync(CancellationToken ct) => Task.Run(WindowsPrinters.List, ct);

    /// <summary>Paper size in millimetres; unknown names fall back to A4.</summary>
    internal static (double Width, double Height) PaperMillimetres(string paperSize) => paperSize.ToUpperInvariant() switch
    {
        "A5" => (148, 210),
        "LETTER" => (215.9, 279.4),
        _ => (210, 297),
    };

    /// <summary>Paper size in inches; unknown names fall back to A4.</summary>
    internal static (double Width, double Height) PaperInches(string paperSize)
    {
        var (w, h) = PaperMillimetres(paperSize);
        return (w / 25.4, h / 25.4);
    }

    /// <summary>Runs one job on the interface thread, one job at a time, with a time limit.</summary>
    private async Task<T> OnUiThreadAsync<T>(TimeSpan limit, Func<CancellationToken, Task<T>> job, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(limit);
            return await dispatcher.InvokeAsync(() => job(timeout.Token)).Task.Unwrap();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Opens the rendered issue and waits until its fonts are ready.</summary>
    private async Task<CoreWebView2> OpenAsync(string htmlPath, CancellationToken ct)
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
        return core;
    }

    /// <summary>Frees the page; keeps the browser process for the next issue.</summary>
    private static void Release(CoreWebView2 core) => core.Navigate("about:blank");

    private CoreWebView2PrintSettings CreateSettings(string paperSize)
    {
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
        return settings;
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
