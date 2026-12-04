using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram;

/// <summary>
/// Telegram channels through the user's own account (MTProto). Each user registers their own application at
/// my.telegram.org: <c>api_id</c> and <c>api_hash</c> are plugin settings, the hash and the session are kept in the
/// encrypted secret store. Read only. Channels are read one at a time; flood waits up to three minutes are waited out.
/// Telegram can be reached through a SOCKS5 proxy or an MTProxy.
/// </summary>
public sealed class TelegramSourcePlugin : ISourcePlugin, IAsyncDisposable
{
    /// <summary>Plugin id, also the folder name under <c>plugin-data</c>.</summary>
    public const string PluginId = "telegram";

    internal const string ApiIdKey = "api_id";
    internal const string ApiHashKey = "api_hash";
    internal const string ChannelKey = "channel";
    internal const string SessionSecret = "session";

    private const int PageSize = 100;
    private const int MaxPages = 20;
    private static readonly TimeSpan MaxFloodWait = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan ChannelListLifetime = TimeSpan.FromMinutes(10);

    private readonly GatewayFactory _factory;
    private readonly (int ApiId, string ApiHash)? _builtInKeys;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, TgChannel> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private IPluginHost? _host;
    private ITelegramGateway? _gateway;
    private (int ApiId, string ApiHash)? _gatewayKeys;
    private TelegramProxy? _gatewayProxy;
    private LoginNeed _expecting;
    private IReadOnlyList<TgChannel>? _myChannels;
    private DateTimeOffset _myChannelsAt;

    /// <summary>
    /// Creates the gateway for the keys, connecting through the proxy; the session comes from and goes to
    /// <see cref="SessionStorage"/>.
    /// </summary>
    internal delegate Task<ITelegramGateway> GatewayFactory(
        int apiId, string apiHash, TelegramProxy proxy, SessionStorage session, IPluginLogger logger, CancellationToken ct);

    /// <summary>Creates the plugin over WTelegramClient, with the default keys of this build if it has any.</summary>
    public TelegramSourcePlugin()
        : this(WTelegramGateway.CreateAsync, ReadBuiltInKeys())
    {
    }

    internal TelegramSourcePlugin(GatewayFactory factory, (int ApiId, string ApiHash)? builtInKeys = null)
    {
        _factory = factory;
        _builtInKeys = builtInKeys;
        // With default keys the user may leave the fields empty; own keys still take precedence.
        PluginSettings = new SettingsSchema(
        [
            new SettingField(ApiIdKey, SettingKind.Integer, Texts.ApiId)
            {
                Required = builtInKeys is null,
                Help = builtInKeys is null ? Texts.ApiIdHelp : Texts.ApiIdHelpBuiltIn,
            },
            new SettingField(ApiHashKey, SettingKind.Secret, Texts.ApiHash) { Required = builtInKeys is null },
            TelegramProxy.Field(),
        ]);
    }

    /// <inheritdoc />
    public PluginInfo Info { get; } = new(PluginId, Texts.Name,
        typeof(TelegramSourcePlugin).Assembly.GetName().Version?.ToString(3) ?? "0", Texts.Description)
    {
        SearchHint = Texts.SearchHint,
    };

    /// <inheritdoc />
    public SettingsSchema PluginSettings { get; }

    /// <inheritdoc />
    public SettingsSchema SourceSettings { get; } = new(
    [
        new SettingField(ChannelKey, SettingKind.Text, Texts.Channel) { Required = true, Help = Texts.ChannelHelp, Placeholder = "@durov" },
    ]);

    private IPluginHost Host => _host ?? throw new InvalidOperationException("The plugin is not initialized.");

    /// <inheritdoc />
    public Task InitializeAsync(IPluginHost host, CancellationToken ct)
    {
        _host = host;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<AuthState> GetAuthStateAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_expecting != LoginNeed.Nothing || await ReadKeysAsync(ct) is null || await Host.Secrets.GetAsync(SessionSecret, ct) is null)
                return new AuthState(AuthStatus.Required);
            var gateway = await EnsureGatewayAsync(ct);
            if (gateway is null || await gateway.GetAccountAsync(ct) is not { } account)
                return new AuthState(AuthStatus.Required);
            // The proxy text is a secret the form never shows back: the state tells which proxy is in use.
            return new AuthState(AuthStatus.Authorized,
                _gatewayProxy is { Kind: not ProxyKind.None } proxy ? Texts.ThroughProxy(account, proxy.ToString()).ToString() : account);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (input is null || _expecting == LoginNeed.Nothing || _gateway is null)
                return await StartLoginAsync(ct);

            try
            {
                var asked = _expecting;
                var need = await _gateway.LoginAsync(input.Trim(), ct);

                // The library asks for the code or the password again when the answer was wrong.
                if (need == asked && need is LoginNeed.Code or LoginNeed.Password)
                    return Ask(need, need == LoginNeed.Code ? Texts.BadCode : Texts.BadPassword);
                return Next(need);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // After any error the library's sign-in cannot go on: the next attempt needs a new client.
                await DisposeAsync();
                _expecting = LoginNeed.Nothing;
                if (e is not TelegramApiException api)
                    throw;
                Host.Logger.Log(PluginLogLevel.Warning, $"Sign-in step refused: {api.Code}");
                switch (api.Code)
                {
                    case "PHONE_NUMBER_INVALID" or "PHONE_NUMBER_BANNED":
                        await EnsureGatewayAsync(ct);
                        return Ask(LoginNeed.PhoneNumber, Texts.BadPhone);
                    case "PHONE_CODE_INVALID" or "PHONE_CODE_EMPTY":
                        return Fail(Texts.BadCode);
                    case "PASSWORD_HASH_INVALID":
                        return Fail(Texts.BadPassword);
                    case "PHONE_CODE_EXPIRED":
                        return Fail(Texts.CodeExpired);
                    case "API_ID_INVALID" or "API_ID_PUBLISHED_FLOOD":
                        return Fail(Texts.BadKeys);
                    case "FLOOD_WAIT":
                        return Fail(Texts.Wait(api.WaitSeconds));
                    default:
                        return Fail(Texts.Failed(api.Code));
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, [EnumeratorCancellation] CancellationToken ct)
    {
        List<(TgChannel Channel, bool Subscribed)> found;
        await _gate.WaitAsync(ct);
        try
        {
            found = await FindChannelsAsync(query.Trim(), ct);
        }
        finally
        {
            _gate.Release();
        }

        foreach (var (channel, subscribed) in found)
        {
            var name = channel.Username is { Length: > 0 } u ? "@" + u : "ID " + channel.Id.ToString(CultureInfo.InvariantCulture);
            var description = subscribed ? LocalizedText.EnRu($"{name} · subscribed", $"{name} · подписка") : (LocalizedText)name;
            yield return new SourceCandidate(channel.Title, description.ToString(), new SettingsValues([new(ChannelKey, ChannelReference.Format(channel))]));
        }
    }

    /// <inheritdoc />
    public async Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var gateway = await EnsureSignedInGatewayAsync(ct);
            var channel = await ResolveChannelAsync(gateway, source.Settings.Get(ChannelKey), ct);
            var last = TelegramCursor.Read(request.Cursor, channel.Id);

            // Newest first, page by page, until the cursor, the start of the window or the limit. A period in the past
            // starts at its end (Telegram dates have whole seconds; the offset date itself is excluded).
            var notAfter = request.NotAfter;
            var window = new List<TgMessage>();
            var offsetId = 0;
            var complete = false;
            for (var page = 0; page < MaxPages && !complete; page++)
            {
                var offsetDate = offsetId == 0 ? notAfter?.AddSeconds(1) : null;
                var messages = await CallAsync(() => gateway.GetHistoryAsync(channel, offsetId, offsetDate, last, PageSize, ct), ct);
                window.AddRange(messages.Where(m => m.Id > last && m.Date >= request.NotBefore && (notAfter is null || m.Date <= notAfter)));
                complete = messages.Count < PageSize || messages.Min(m => m.Date) < request.NotBefore
                    || Posts.Build(channel, window).Count >= request.MaxItems;
                if (!complete)
                    offsetId = messages.Min(m => m.Id);
            }

            if (!complete)
            {
                Host.Logger.Log(PluginLogLevel.Warning,
                    $"Channel {channel.Id}: stopped after {MaxPages * PageSize} messages before reaching the start of the window; older posts are left out");
            }

            var items = Posts.Build(channel, window).OrderByDescending(i => i.PublishedAt).Take(Math.Max(1, request.MaxItems)).ToList();
            items.AddRange(await LoadAncestorsAsync(gateway, channel, window, items, request.MaxThreadDepth, ct));
            var newest = window.Count > 0 ? Math.Max(last, window.Max(m => m.Id)) : last;
            Host.Logger.Log(PluginLogLevel.Information,
                $"Channel {channel.Id}: {window.Count} new messages, {items.Count(i => !i.ContextOnly)} posts, {items.Count(i => i.ContextOnly)} context");
            return new FetchResult(items, TelegramCursor.Write(channel.Id, newest));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_gateway is not null)
            await _gateway.DisposeAsync();
        _gateway = null;
    }

    private async Task<AuthStep> StartLoginAsync(CancellationToken ct)
    {
        _expecting = LoginNeed.Nothing;
        if (await ReadKeysAsync(ct) is null)
            return Fail(Texts.NeedKeys);

        // A new sign-in starts from a clean session, so another account can be used.
        await DisposeAsync();
        await Host.Secrets.SetAsync(SessionSecret, null, ct);
        _myChannels = null;
        _resolved.Clear();
        if (await EnsureGatewayAsync(ct) is null)
            return Fail(Texts.NeedKeys);
        return Ask(LoginNeed.PhoneNumber);
    }

    private AuthStep Next(LoginNeed need)
    {
        switch (need)
        {
            case LoginNeed.Nothing:
                _expecting = LoginNeed.Nothing;
                Host.Logger.Log(PluginLogLevel.Information, "Signed in to Telegram");
                return AuthStep.Done();
            case LoginNeed.SignUp:
                return Fail(Texts.NoAccount);
            default:
                return Ask(need);
        }
    }

    private AuthStep Ask(LoginNeed need, LocalizedText? message = null)
    {
        _expecting = need;
        return need switch
        {
            LoginNeed.Code => new AuthStep(AuthStepKind.Input, Texts.AskCode, false, message),
            LoginNeed.Password => new AuthStep(AuthStepKind.Input, Texts.AskPassword, true, message),
            _ => new AuthStep(AuthStepKind.Input, Texts.AskPhone, false, message),
        };
    }

    private AuthStep Fail(LocalizedText message)
    {
        _expecting = LoginNeed.Nothing;
        return AuthStep.Fail(message);
    }

    /// <summary>The user's keys when both are entered, otherwise the default keys of this build, if any.</summary>
    private async Task<(int ApiId, string ApiHash)?> ReadKeysAsync(CancellationToken ct)
    {
        var apiId = Host.GetPluginSettings().GetInt(ApiIdKey, 0);
        var apiHash = (await Host.Secrets.GetAsync(ApiHashKey, ct))?.Trim();
        return apiId > 0 && !string.IsNullOrEmpty(apiHash) ? (apiId, apiHash) : _builtInKeys;
    }

    /// <summary>Default keys compiled into this build (see the project file), or <c>null</c>.</summary>
    internal static (int ApiId, string ApiHash)? ReadBuiltInKeys()
    {
        var metadata = typeof(TelegramSourcePlugin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        return metadata.GetValueOrDefault("PaperAi.Telegram.ApiId") is { } id
               && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var apiId) && apiId > 0
               && metadata.GetValueOrDefault("PaperAi.Telegram.ApiHash") is { Length: > 0 } hash
            ? (apiId, hash.Trim())
            : null;
    }

    /// <summary>
    /// The gateway for the current keys and proxy, recreated when they change; <c>null</c> without keys. Proxy settings
    /// that cannot work throw with a text for the user.
    /// </summary>
    private async Task<ITelegramGateway?> EnsureGatewayAsync(CancellationToken ct)
    {
        if (await ReadKeysAsync(ct) is not { } keys)
            return null;
        var proxy = TelegramProxy.Parse(await Host.Secrets.GetAsync(TelegramProxy.Key, ct));
        if (_gateway is not null && _gatewayKeys == keys && _gatewayProxy == proxy)
            return _gateway;
        await DisposeAsync();
        var session = await SessionStorage.LoadAsync(Host.Secrets, SessionSecret, ct);
        if (proxy.Kind != ProxyKind.None)
            Host.Logger.Log(PluginLogLevel.Information, $"Connecting to Telegram through {proxy}");
        _gateway = await _factory(keys.ApiId, keys.ApiHash, proxy, session, Host.Logger, ct);
        _gatewayKeys = keys;
        _gatewayProxy = proxy;
        return _gateway;
    }

    private async Task<ITelegramGateway> EnsureSignedInGatewayAsync(CancellationToken ct)
    {
        if (_expecting == LoginNeed.Nothing && await Host.Secrets.GetAsync(SessionSecret, ct) is not null
            && await EnsureGatewayAsync(ct) is { } gateway && await gateway.GetAccountAsync(ct) is not null)
            return gateway;
        throw new InvalidOperationException(Texts.NotSignedIn.ToString());
    }

    /// <summary>Subscriptions matching the query first, then the channel named by it, then the global search.</summary>
    private async Task<List<(TgChannel, bool)>> FindChannelsAsync(string query, CancellationToken ct)
    {
        var result = new List<(TgChannel, bool)>();
        if (query.Length == 0)
            return result;
        var gateway = await EnsureSignedInGatewayAsync(ct);

        var mine = await GetMyChannelsAsync(gateway, ct);
        var reference = ChannelReference.Parse(query);
        bool Matches(TgChannel c) =>
            c.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || (c.Username?.Contains(query.TrimStart('@'), StringComparison.OrdinalIgnoreCase) ?? false)
            || (reference?.Id is { } id && c.Id == id)
            || (reference?.Username is { } u && string.Equals(c.Username, u, StringComparison.OrdinalIgnoreCase));
        result.AddRange(mine.Where(Matches).Select(c => (c, true)));

        void Add(TgChannel? c)
        {
            if (c is { IsBroadcast: true } && !result.Any(r => r.Item1.Id == c.Id))
                result.Add((c, false));
        }

        if (reference?.Username is { } username)
            Add(await CallAsync(() => gateway.ResolveAsync(username, ct), ct));
        if (query.Length >= 3)
        {
            foreach (var c in await CallAsync(() => gateway.SearchAsync(query, ct), ct))
                Add(c);
        }

        return result;
    }

    private async Task<IReadOnlyList<TgChannel>> GetMyChannelsAsync(ITelegramGateway gateway, CancellationToken ct)
    {
        var now = Host.TimeProvider.GetUtcNow();
        if (_myChannels is null || now - _myChannelsAt > ChannelListLifetime)
        {
            _myChannels = (await CallAsync(() => gateway.GetMyChannelsAsync(ct), ct)).Where(c => c.IsBroadcast).ToList();
            _myChannelsAt = now;
        }

        return _myChannels;
    }

    /// <summary>
    /// Finds the source's channel: among the subscriptions, by username (remembered, as Telegram limits lookups),
    /// or by id among the channels the account knows.
    /// </summary>
    private async Task<TgChannel> ResolveChannelAsync(ITelegramGateway gateway, string? value, CancellationToken ct)
    {
        var reference = ChannelReference.Parse(value)
                        ?? throw new InvalidOperationException($"\"{value}\" is not a channel: use @username, a t.me link or an id.");
        var mine = await GetMyChannelsAsync(gateway, ct);
        if (reference.Id is { } id)
        {
            return mine.FirstOrDefault(c => c.Id == id)
                   ?? throw new InvalidOperationException($"Channel {id} is unknown to this account: subscribe to it or use its @username.");
        }

        var username = reference.Username!;
        if (mine.FirstOrDefault(c => string.Equals(c.Username, username, StringComparison.OrdinalIgnoreCase)) is { } subscribed)
            return subscribed;
        if (_resolved.TryGetValue(username, out var known))
            return known;
        var resolved = await CallAsync(() => gateway.ResolveAsync(username, ct), ct)
                       ?? throw new InvalidOperationException($"Channel @{username} was not found.");
        _resolved[username] = resolved;
        return resolved;
    }

    /// <summary>Posts answered by the new ones but outside the window, up to the thread depth, as context.</summary>
    private async Task<List<NewsItem>> LoadAncestorsAsync(
        ITelegramGateway gateway, TgChannel channel, List<TgMessage> window, List<NewsItem> items, int depth, CancellationToken ct)
    {
        var context = new List<TgMessage>();
        var known = window.Select(m => m.Id).ToHashSet();
        var wanted = items.Select(i => i.ReplyToExternalId).OfType<string>().Select(r => int.Parse(r, CultureInfo.InvariantCulture))
            .Where(id => !known.Contains(id)).Distinct().ToList();
        for (var level = 0; level < depth && wanted.Count > 0; level++)
        {
            var found = await CallAsync(() => gateway.GetMessagesAsync(channel, wanted, ct), ct);
            context.AddRange(found);
            known.UnionWith(wanted);
            wanted = found.Select(m => m.ReplyToId).OfType<int>().Where(id => !known.Contains(id)).Distinct().ToList();
        }

        return Posts.Build(channel, context, contextOnly: true);
    }

    /// <summary>Waits out short flood waits (up to three minutes, twice at most); longer ones fail the source.</summary>
    private async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await call();
            }
            catch (TelegramApiException e) when (e.Code == "FLOOD_WAIT" && attempt < 2 && TimeSpan.FromSeconds(e.WaitSeconds) <= MaxFloodWait)
            {
                Host.Logger.Log(PluginLogLevel.Warning, $"Telegram asked to wait {e.WaitSeconds} s");
                await Task.Delay(TimeSpan.FromSeconds(e.WaitSeconds + 1), Host.TimeProvider, ct);
            }
        }
    }
}

/// <summary>The MTProto session, kept encrypted in the plugin's secret store.</summary>
internal sealed class SessionStorage
{
    private readonly ISecretStore _secrets;
    private readonly string _name;

    private SessionStorage(ISecretStore secrets, string name, byte[]? data)
    {
        _secrets = secrets;
        _name = name;
        Data = data;
    }

    /// <summary>The stored session, or <c>null</c> for a new one.</summary>
    public byte[]? Data { get; private set; }

    public static async Task<SessionStorage> LoadAsync(ISecretStore secrets, string name, CancellationToken ct)
    {
        var text = await secrets.GetAsync(name, ct);
        byte[]? data = null;
        if (!string.IsNullOrEmpty(text))
        {
            try
            {
                data = Convert.FromBase64String(text);
            }
            catch (FormatException)
            {
                // A damaged session means signing in again.
            }
        }

        return new SessionStorage(secrets, name, data);
    }

    /// <summary>Stores a new state of the session. Called by the Telegram library, synchronously.</summary>
    /// <remarks>
    /// The library may call this on the caller's thread, which can be the interface thread. Blocking there on an
    /// asynchronous write that wants to resume on the same thread hangs the window, so the write runs on the
    /// thread pool and this thread only waits for it.
    /// </remarks>
    public void Save(byte[] data)
    {
        Data = data;
        var text = Convert.ToBase64String(data);
        Task.Run(() => _secrets.SetAsync(_name, text, CancellationToken.None)).GetAwaiter().GetResult();
    }
}
