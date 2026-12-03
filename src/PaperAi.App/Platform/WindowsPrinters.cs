using System.Printing;
using PaperAi.Core.Output;

namespace PaperAi.App.Platform;

/// <summary>Printers known to Windows, through the WPF print system (System.Printing).</summary>
internal static class WindowsPrinters
{
    private const double MillimetresPerDip = 25.4 / 96;

    /// <summary>Local and connected printers, by name, and the default one.</summary>
    public static PrinterList List()
    {
        using var server = new LocalPrintServer();
        var names = new List<string>();
        using (var queues = server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]))
        {
            foreach (var queue in queues)
            {
                using (queue)
                    names.Add(queue.FullName);
            }
        }

        string? defaultName = null;
        try
        {
            using var queue = LocalPrintServer.GetDefaultPrintQueue();
            defaultName = queue?.FullName;
        }
        catch (Exception e) when (e is PrintSystemException or InvalidOperationException)
        {
            // No default printer.
        }

        return new PrinterList(names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList(), defaultName);
    }

    /// <summary>Whether the default paper of the printer has this size (either orientation, within 2 mm).</summary>
    public static bool DefaultPaperIs(string printerName, double widthMm, double heightMm)
    {
        try
        {
            using var server = new LocalPrintServer();
            using var queue = new PrintQueue(server, printerName);
            var size = queue.DefaultPrintTicket?.PageMediaSize;
            if (size?.Width is not { } w || size.Height is not { } h)
                return false;
            static bool Near(double a, double b) => Math.Abs(a - b) <= 2;
            var (pw, ph) = (w * MillimetresPerDip, h * MillimetresPerDip);
            return (Near(pw, widthMm) && Near(ph, heightMm)) || (Near(pw, heightMm) && Near(ph, widthMm));
        }
        catch (Exception e) when (e is PrintSystemException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }
}
