using System.IO;
using Microsoft.Win32;
using PaperAi.Core.Platform;

namespace PaperAi.App.Platform;

/// <summary>
/// Starting with Windows through the current user's <c>Run</c> key. The entry points to this copy of the program
/// with <c>--autostart</c> (and the data folder, when it was given explicitly). An entry of another copy counts as
/// "off" for this one. Turning it on also clears a "disabled" mark left by Task Manager's Startup tab.
/// </summary>
internal sealed class RegistryAutostart(string executablePath, string? dataDirectoryOverride) : IAutostart
{
    /// <summary>Command line flag of a start by Windows.</summary>
    public const string Flag = "--autostart";

    private const string ValueName = "Paper AI";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <inheritdoc />
    public bool IsEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(ValueName) is not string command || !PointsToThisCopy(command))
            return false;

        // Task Manager keeps the entry but marks it disabled: the first byte is odd.
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    /// <inheritdoc />
    public void SetEnabled(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            run.SetValue(ValueName, Command(), RegistryValueKind.String);
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    internal string Command()
    {
        var command = $"\"{executablePath}\" {Flag}";
        if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
            command += $" --data \"{Path.GetFullPath(dataDirectoryOverride).TrimEnd(Path.DirectorySeparatorChar)}\"";
        return command;
    }

    private bool PointsToThisCopy(string command) =>
        command.Contains(executablePath, StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrWhiteSpace(dataDirectoryOverride)
            ? !command.Contains("--data", StringComparison.OrdinalIgnoreCase)
            : command.Contains(Path.GetFullPath(dataDirectoryOverride).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
}
