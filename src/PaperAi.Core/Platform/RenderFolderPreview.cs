using PaperAi.Core.Paths;

namespace PaperAi.Core.Platform;

/// <summary>
/// Previews rendered issues by mapping the render folder to a base address that the host serves: a virtual host of
/// WebView2 in the desktop window, a path of the built-in server in the web mode.
/// </summary>
/// <param name="paths">Application folders.</param>
/// <param name="baseUrl">Address of the render folder, ending with a slash; may be relative to the page.</param>
public sealed class RenderFolderPreview(IAppPaths paths, string baseUrl) : IIssuePreviewHost
{
    /// <inheritdoc />
    public string? GetPreviewUrl(string renderedHtmlPath)
    {
        var root = Path.GetFullPath(paths.RenderDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(renderedHtmlPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root, comparison))
            return null;
        var relative = full[root.Length..].Replace(Path.DirectorySeparatorChar, '/');
        // The version makes the frame reload a file that was rendered again under the same name.
        return $"{baseUrl}{string.Join('/', relative.Split('/').Select(Uri.EscapeDataString))}?v={File.GetLastWriteTimeUtc(full).Ticks}";
    }
}
