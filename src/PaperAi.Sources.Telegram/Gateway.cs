namespace PaperAi.Sources.Telegram;

/// <summary>A channel as the plugin needs it.</summary>
/// <param name="Id">Channel id (without the -100 prefix of the Bot API).</param>
/// <param name="AccessHash">Access hash for requests.</param>
/// <param name="Title">Title.</param>
/// <param name="Username">Public username without @, if any.</param>
/// <param name="IsBroadcast">A channel rather than a group.</param>
internal sealed record TgChannel(long Id, long AccessHash, string Title, string? Username, bool IsBroadcast);

/// <summary>A message as the plugin needs it.</summary>
/// <param name="Id">Message id within the channel.</param>
/// <param name="Date">When it was posted.</param>
/// <param name="Text">Text or caption.</param>
/// <param name="Links">Addresses from the text, hidden links, buttons and the link preview.</param>
/// <param name="ReplyToId">The message of the same channel it answers.</param>
/// <param name="GroupedId">Album id: messages of one album share it.</param>
/// <param name="IsService">A service message (pinned, title changed...).</param>
internal sealed record TgMessage(int Id, DateTimeOffset Date, string Text, IReadOnlyList<string> Links, int? ReplyToId, long? GroupedId, bool IsService);

/// <summary>What Telegram asks for next while signing in.</summary>
internal enum LoginNeed
{
    /// <summary>Signed in.</summary>
    Nothing,
    PhoneNumber,
    Code,
    Password,

    /// <summary>The number has no Telegram account (sign-up is not supported).</summary>
    SignUp,
}

/// <summary>An error reported by Telegram, such as <c>PHONE_CODE_INVALID</c> or <c>FLOOD_WAIT_X</c>.</summary>
internal sealed class TelegramApiException(string code, int waitSeconds = 0, Exception? inner = null)
    : Exception($"Telegram error {code}", inner)
{
    /// <summary>Error code without the number, for example <c>FLOOD_WAIT</c>.</summary>
    public string Code { get; } = code;

    /// <summary>Seconds Telegram asks to wait (flood control), 0 otherwise.</summary>
    public int WaitSeconds { get; } = waitSeconds;
}

/// <summary>The Telegram connection, read-only: the plugin never sends messages, joins chats or marks anything read.</summary>
internal interface ITelegramGateway : IAsyncDisposable
{
    /// <summary>Passes the user's answer (phone, code, password) and returns what is needed next.</summary>
    Task<LoginNeed> LoginAsync(string answer, CancellationToken ct);

    /// <summary>Display name of the signed-in account, or <c>null</c> when the session is not signed in.</summary>
    Task<string?> GetAccountAsync(CancellationToken ct);

    /// <summary>Channels the account is subscribed to.</summary>
    Task<IReadOnlyList<TgChannel>> GetMyChannelsAsync(CancellationToken ct);

    /// <summary>Global search of public channels.</summary>
    Task<IReadOnlyList<TgChannel>> SearchAsync(string query, CancellationToken ct);

    /// <summary>A public channel by username, or <c>null</c>.</summary>
    Task<TgChannel?> ResolveAsync(string username, CancellationToken ct);

    /// <summary>
    /// Messages newer than <paramref name="minId"/>, older than <paramref name="offsetId"/> (0: the newest) and sent
    /// before <paramref name="offsetDate"/> (<c>null</c>: any time), newest first.
    /// </summary>
    Task<IReadOnlyList<TgMessage>> GetHistoryAsync(TgChannel channel, int offsetId, DateTimeOffset? offsetDate, int minId, int limit, CancellationToken ct);

    /// <summary>Messages by id; missing ones are left out.</summary>
    Task<IReadOnlyList<TgMessage>> GetMessagesAsync(TgChannel channel, IReadOnlyList<int> ids, CancellationToken ct);
}
