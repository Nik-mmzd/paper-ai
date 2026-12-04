using System.Globalization;
using PaperAi.Plugins;
using TL;

namespace PaperAi.Sources.Telegram;

/// <summary>
/// The gateway over WTelegramClient. Read-only by construction: only history, lookups and sign-in are called.
/// The library takes no cancellation tokens, so calls are abandoned with <c>WaitAsync</c> on cancellation.
/// </summary>
internal sealed class WTelegramGateway : ITelegramGateway
{
    private readonly WTelegram.Client _client;

    private WTelegramGateway(WTelegram.Client client) => _client = client;

    /// <summary>Creates a client over the stored session, through the proxy if any; nothing is sent until the first call.</summary>
    public static Task<ITelegramGateway> CreateAsync(
        int apiId, string apiHash, TelegramProxy proxy, SessionStorage session, IPluginLogger logger, CancellationToken ct)
    {
        // Static in the library: the last created client's logger wins, which is fine with one client per plugin.
        WTelegram.Helpers.Log = (level, message) =>
        {
            if (level >= 3)
                logger.Log(level >= 4 ? PluginLogLevel.Error : PluginLogLevel.Warning, "WTelegram: " + message);
        };

        var version = typeof(WTelegramGateway).Assembly.GetName().Version?.ToString(3) ?? "0";
        string? Config(string what) => what switch
        {
            "api_id" => apiId.ToString(CultureInfo.InvariantCulture),
            "api_hash" => apiHash,
            "device_model" => "PC",
            "app_version" => "Paper AI " + version,
            // Accept the stored session for whichever account it belongs to.
            "user_id" => "-1",
            // Everything the user types goes through Login(); never let the library ask the console.
            _ => null,
        };

        var client = new WTelegram.Client(Config, session.Data, session.Save)
        {
            // Flood waits are handled by the plugin, which can be cancelled.
            FloodRetryThreshold = 0,
        };
        switch (proxy.Kind)
        {
            case ProxyKind.MTProxy:
                client.MTProxyUrl = proxy.MTProxyUrl;
                break;
            case ProxyKind.Socks5:
                // Every connection of the client, to any data center, goes through the proxy.
                client.TcpHandler = (host, port) => Socks5.ConnectAsync(proxy, host, port, CancellationToken.None);
                break;
        }

        return Task.FromResult<ITelegramGateway>(new WTelegramGateway(client));
    }

    public async Task<LoginNeed> LoginAsync(string answer, CancellationToken ct)
    {
        var next = await Call(_client.Login(answer), ct);
        return next switch
        {
            null => LoginNeed.Nothing,
            "verification_code" or "email_verification_code" => LoginNeed.Code,
            "password" => LoginNeed.Password,
            "name" or "first_name" or "last_name" or "email" => LoginNeed.SignUp,
            "phone_number" => LoginNeed.PhoneNumber,
            _ => throw new TelegramApiException("LOGIN_" + next.ToUpperInvariant()),
        };
    }

    public async Task<string?> GetAccountAsync(CancellationToken ct)
    {
        if (_client.User is null)
        {
            if (_client.UserId == 0)
                return null;
            try
            {
                await Call(_client.LoginUserIfNeeded(reloginOnFailedResume: false), ct);
            }
            catch (TelegramApiException)
            {
                // Revoked or expired session: the user signs in again.
                return null;
            }
        }

        var user = _client.User;
        if (user is null)
            return null;
        var name = $"{user.first_name} {user.last_name}".Trim();
        return user.MainUsername is { Length: > 0 } username ? $"{name} (@{username})".Trim() : name;
    }

    public async Task<IReadOnlyList<TgChannel>> GetMyChannelsAsync(CancellationToken ct)
    {
        var chats = await Call(_client.Messages_GetAllChats(), ct);
        return chats.chats.Values.OfType<Channel>().Where(c => c.IsActive).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<TgChannel>> SearchAsync(string query, CancellationToken ct)
    {
        var found = await Call(_client.Contacts_Search(query, 20), ct);
        return found.chats.Values.OfType<Channel>().Select(Map).ToList();
    }

    public async Task<TgChannel?> ResolveAsync(string username, CancellationToken ct)
    {
        try
        {
            var resolved = await Call(_client.Contacts_ResolveUsername(username), ct);
            return resolved.Channel is { } channel ? Map(channel) : null;
        }
        catch (TelegramApiException e) when (e.Code is "USERNAME_NOT_OCCUPIED" or "USERNAME_INVALID")
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<TgMessage>> GetHistoryAsync(
        TgChannel channel, int offsetId, DateTimeOffset? offsetDate, int minId, int limit, CancellationToken ct)
    {
        var result = await Call(_client.Messages_GetHistory(new InputPeerChannel(channel.Id, channel.AccessHash),
            offset_id: offsetId, offset_date: offsetDate?.UtcDateTime ?? default, limit: limit, min_id: minId), ct);
        return result.Messages.Select(Map).OfType<TgMessage>().ToList();
    }

    public async Task<IReadOnlyList<TgMessage>> GetMessagesAsync(TgChannel channel, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var input = ids.Select(id => (InputMessage)new InputMessageID { id = id }).ToArray();
        var result = await Call(_client.Channels_GetMessages(new InputChannel(channel.Id, channel.AccessHash), input), ct);
        return result.Messages.Select(Map).OfType<TgMessage>().ToList();
    }

    public async ValueTask DisposeAsync() => await _client.DisposeAsync();

    internal static TgChannel Map(Channel channel) =>
        new(channel.id, channel.access_hash, channel.title, channel.MainUsername, channel.IsChannel);

    /// <summary>A message with its text and every address in it; service and empty messages become service ones.</summary>
    internal static TgMessage? Map(MessageBase message)
    {
        if (message is not Message m)
            return message is MessageService or MessageEmpty
                ? new TgMessage(message.ID, new DateTimeOffset(DateTime.SpecifyKind(message.Date, DateTimeKind.Utc)), "", [], null, null, true)
                : null;

        var text = m.message ?? "";
        var links = new List<string>();
        foreach (var entity in m.entities ?? [])
        {
            switch (entity)
            {
                case MessageEntityTextUrl hidden:
                    links.Add(hidden.url);
                    break;
                case MessageEntityUrl when entity.offset >= 0 && entity.offset + entity.length <= text.Length:
                    links.Add(text.Substring(entity.offset, entity.length));
                    break;
            }
        }

        if (m.reply_markup is ReplyInlineMarkup markup)
        {
            foreach (var row in markup.rows ?? [])
            {
                foreach (var button in row.buttons ?? [])
                {
                    if (button.type is InlineButtonTypeUrl url)
                        links.Add(url.url);
                    else if (button.type is InlineButtonTypeUrlAuth auth)
                        links.Add(auth.url);
                }
            }
        }

        if (m.media is MessageMediaWebPage { webpage: { } page } && !string.IsNullOrEmpty(page.Url))
            links.Add(page.Url);

        // Only replies within the same channel make a thread.
        int? reply = m.ReplyHeader is { reply_to_peer_id: null } header && header.reply_to_msg_id > 0 ? header.reply_to_msg_id : null;
        return new TgMessage(m.id, new DateTimeOffset(DateTime.SpecifyKind(m.date, DateTimeKind.Utc)), text,
            links.Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.Ordinal).ToList(),
            reply, m.grouped_id != 0 ? m.grouped_id : null, false);
    }

    /// <summary>Awaits a library call with cancellation and turns Telegram errors into <see cref="TelegramApiException"/>.</summary>
    private static async Task<T> Call<T>(Task<T> call, CancellationToken ct)
    {
        try
        {
            return await call.WaitAsync(ct);
        }
        catch (RpcException e)
        {
            var code = e.Message.EndsWith("_X", StringComparison.Ordinal) ? e.Message[..^2] : e.Message;
            throw new TelegramApiException(code, e.X, e);
        }
    }
}
