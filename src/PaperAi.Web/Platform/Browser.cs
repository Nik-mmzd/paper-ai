using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace PaperAi.Web.Platform;

/// <summary>Opens an address in the default browser of the user.</summary>
internal static class Browser
{
    /// <summary>
    /// Tries to open <paramref name="address"/>; returns <c>false</c> when there is no graphical session or the
    /// system has no opener. The address is printed anyway, so a failure only means one more click for the user.
    /// </summary>
    public static bool TryOpen(string address, ILogger logger)
    {
        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            start = new ProcessStartInfo(address) { UseShellExecute = true };
        }
        else if (OperatingSystem.IsMacOS())
        {
            start = new ProcessStartInfo("open", [address]);
        }
        else
        {
            // A server without a desktop: nothing to open the address with.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            {
                logger.LogInformation("No graphical session; the browser is not opened");
                return false;
            }

            start = new ProcessStartInfo("xdg-open", [address]);
        }

        // Output is not redirected: the browser the opener starts would inherit the pipes and could fail on them later.
        try
        {
            using var process = Process.Start(start);
            logger.LogInformation("Opened {Address} in the browser", address);
            return process is not null || start.UseShellExecute;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogWarning("Could not open the browser: {Error}", e.Message);
            return false;
        }
    }
}
