namespace PaperAi.Core.Platform;

/// <summary>Opens files and folders with the system shell. Not available in the web mode.</summary>
public interface IShellLauncher
{
    /// <summary>Opens a file with its default application.</summary>
    void OpenFile(string path);

    /// <summary>Opens a folder in the file manager.</summary>
    void OpenFolder(string path);
}

/// <summary>Makes rendered issues viewable inside the interface.</summary>
public interface IIssuePreviewHost
{
    /// <summary>Returns an address the interface can load in a frame, or <c>null</c> if the file is outside the render folder.</summary>
    string? GetPreviewUrl(string renderedHtmlPath);
}
