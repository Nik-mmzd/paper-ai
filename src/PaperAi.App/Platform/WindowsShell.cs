using System.Diagnostics;
using System.IO;
using PaperAi.Core.Paths;
using PaperAi.Core.Platform;

namespace PaperAi.App.Platform;

/// <summary>Opens files and folders with Explorer.</summary>
public sealed class WindowsShell : IShellLauncher
{
    /// <inheritdoc />
    public void OpenFile(string path)
    {
        if (File.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    /// <inheritdoc />
    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }
}

/// <summary>
/// Serves the render folder to the interface's WebView2 under a virtual host name
/// (mapped in <see cref="MainWindow"/>).
/// </summary>
public sealed class VirtualHostPreview(IAppPaths paths) : IIssuePreviewHost
{
    /// <summary>Host name mapped to <see cref="IAppPaths.RenderDirectory"/>.</summary>
    public const string HostName = "render.paperai.local";

    /// <inheritdoc />
    public string? GetPreviewUrl(string renderedHtmlPath)
    {
        var root = Path.GetFullPath(paths.RenderDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(renderedHtmlPath);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return null;
        var relative = full[root.Length..].Replace(Path.DirectorySeparatorChar, '/');
        return $"https://{HostName}/{string.Join('/', relative.Split('/').Select(Uri.EscapeDataString))}?v={File.GetLastWriteTimeUtc(full).Ticks}";
    }
}
