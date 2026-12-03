namespace PaperAi.UI;

/// <summary>The window that hosts the interface, as seen by background services. Absent in the web mode.</summary>
public interface IAppWindow
{
    /// <summary>Whether the window is on screen (not closed to the tray and not minimized).</summary>
    bool IsVisible { get; }

    /// <summary>Opens the window on the issues screen with the issue selected; <c>null</c> selects the latest one.</summary>
    void ShowIssue(long? issueId);

    /// <summary>Quits the program, as "Exit" in the tray menu does: a running collection asks first.</summary>
    void Exit();
}

/// <summary>
/// Requests from outside the interface (tray menu, notifications) to show an issue. The layout performs them
/// when it is rendered, including a request made before the window existed.
/// </summary>
public sealed class IssueNavigation
{
    private readonly Lock _lock = new();
    private bool _pending;
    private long? _issueId;

    /// <summary>Raised when a request arrives. May come from any thread.</summary>
    public event Action? Requested;

    /// <summary>Asks the interface to show an issue; <c>null</c> means the issues screen with the latest one.</summary>
    public void Request(long? issueId)
    {
        lock (_lock)
        {
            _pending = true;
            _issueId = issueId;
        }

        Requested?.Invoke();
    }

    /// <summary>Takes the pending request, if any.</summary>
    public bool TryTake(out long? issueId)
    {
        lock (_lock)
        {
            issueId = _issueId;
            if (!_pending)
                return false;
            _pending = false;
            _issueId = null;
            return true;
        }
    }

    /// <summary>The address of the issues screen showing the issue.</summary>
    public static string Address(long? issueId) =>
        issueId is { } id ? "?issue=" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
}
