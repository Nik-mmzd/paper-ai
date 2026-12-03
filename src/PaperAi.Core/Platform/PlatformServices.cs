namespace PaperAi.Core.Platform;

/// <summary>Opens files and folders with the system shell. Not available in the web mode.</summary>
public interface IShellLauncher
{
    /// <summary>Opens a file with its default application.</summary>
    void OpenFile(string path);

    /// <summary>Opens a folder in the file manager.</summary>
    void OpenFolder(string path);
}

/// <summary>Look of a notification.</summary>
public enum NotificationKind
{
    Info,
    Warning,
    Error,
}

/// <summary>System notifications (on Windows, from the tray icon).</summary>
public interface INotifier
{
    /// <summary>Shows a notification; a newer one replaces an older one.</summary>
    /// <param name="title">Short first line.</param>
    /// <param name="message">One or two sentences.</param>
    /// <param name="kind">Look.</param>
    /// <param name="onClick">Runs on the interface thread when the user clicks the notification.</param>
    void Notify(string title, string message, NotificationKind kind, Action? onClick);
}

/// <summary>Starting the application together with the operating system.</summary>
public interface IAutostart
{
    /// <summary>Whether this copy of the application starts with the system.</summary>
    bool IsEnabled();

    /// <summary>Turns starting with the system on or off. At such a start no window is shown, only the tray icon.</summary>
    void SetEnabled(bool enabled);
}

/// <summary>Makes rendered issues viewable inside the interface.</summary>
public interface IIssuePreviewHost
{
    /// <summary>Returns an address the interface can load in a frame, or <c>null</c> if the file is outside the render folder.</summary>
    string? GetPreviewUrl(string renderedHtmlPath);
}
