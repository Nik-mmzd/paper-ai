namespace PaperAi.UI.Components;

/// <summary>Look of a <see cref="Notice"/>.</summary>
public enum NoticeKind
{
    /// <summary>Neutral information.</summary>
    Info,

    /// <summary>Something finished well.</summary>
    Success,

    /// <summary>Finished, but something needs attention.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>A message for a <see cref="Notice"/>.</summary>
/// <param name="Kind">Look.</param>
/// <param name="Text">Short plain line.</param>
/// <param name="Detail">Technical details, hidden until expanded.</param>
public sealed record UiMessage(NoticeKind Kind, string Text, string? Detail = null)
{
    /// <summary>An error with technical details from an exception.</summary>
    public static UiMessage FromException(string text, Exception e) => new(NoticeKind.Error, text, e.Message);
}
