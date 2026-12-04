using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;
using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram;

/// <summary>How the plugin reaches Telegram.</summary>
internal enum ProxyKind
{
    /// <summary>Directly.</summary>
    None,

    /// <summary>Through a SOCKS5 proxy, with or without a login.</summary>
    Socks5,

    /// <summary>Through an MTProxy, Telegram's own kind of proxy, given by a <c>t.me/proxy</c> link.</summary>
    MTProxy,
}

/// <summary>The proxy of the plugin. Equal values mean the same connection, so a change makes a new client.</summary>
/// <param name="Kind">The kind of proxy.</param>
/// <param name="Host">The proxy server.</param>
/// <param name="Port">Its port.</param>
/// <param name="User">SOCKS5: the login, if the proxy asks for one.</param>
/// <param name="Password">SOCKS5: the password.</param>
/// <param name="MTProxyUrl">MTProxy: the link in the <c>https://t.me/proxy?server=…&amp;port=…&amp;secret=…</c> form.</param>
internal sealed record TelegramProxy(
    ProxyKind Kind, string Host = "", int Port = 0, string? User = null, string? Password = null, string? MTProxyUrl = null)
{
    /// <summary>Key of the setting; a secret, since the text holds the password or the MTProxy secret.</summary>
    public const string Key = "proxy";

    private const int DefaultSocksPort = 1080;

    /// <summary>A direct connection.</summary>
    public static TelegramProxy None { get; } = new(ProxyKind.None);

    /// <summary>The field of the plugin settings form: one text for either kind of proxy.</summary>
    public static SettingField Field() => new(Key, SettingKind.Secret, Texts.Proxy)
    {
        Help = Texts.ProxyHelp,
        Placeholder = "socks5://user:password@proxy.example.com:1080",
    };

    /// <summary>
    /// The proxy from the stored text: <c>socks5://[login[:password]@]server[:port]</c>, a <c>t.me/socks?…</c> or
    /// <c>tg://socks?…</c> link, or a <c>t.me/proxy?…</c> or <c>tg://proxy?…</c> link of an MTProxy. A blank text means a
    /// direct connection; anything else throws with a text for the user.
    /// </summary>
    public static TelegramProxy Parse(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return None;
        return ParseSocksUrl(text) ?? ParseTelegramLink(text) ?? throw new InvalidOperationException(Texts.ProxyNotRecognized.ToString());
    }

    /// <summary>For the user and the log: the kind and the server, without the password or the MTProxy secret.</summary>
    public override string ToString() => Kind switch
    {
        ProxyKind.Socks5 => $"SOCKS5 {Address}",
        ProxyKind.MTProxy => $"MTProxy {Address}",
        _ => "no proxy",
    };

    private string Address => (Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]" : Host) + ":" + Port.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>socks5://login:password@server:port</c>; the login and the password may be percent-encoded.</summary>
    private static TelegramProxy? ParseSocksUrl(string text)
    {
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0 || text[..scheme].ToLowerInvariant() is not ("socks5" or "socks5h" or "socks"))
            return null;
        var rest = text[(scheme + 3)..].TrimEnd('/');

        // The last @ ends the login, so a password may hold an @ of its own.
        string? user = null, password = null;
        var at = rest.LastIndexOf('@');
        if (at >= 0)
        {
            var login = rest[..at];
            rest = rest[(at + 1)..];
            var colon = login.IndexOf(':', StringComparison.Ordinal);
            user = Uri.UnescapeDataString(colon < 0 ? login : login[..colon]);
            password = colon < 0 ? "" : Uri.UnescapeDataString(login[(colon + 1)..]);
        }

        if (!SplitHostPort(rest, out var host, out var port))
            throw new InvalidOperationException(Texts.ProxyNotRecognized.ToString());
        return Socks(host, port, user, password);
    }

    /// <summary>The links Telegram itself shares proxies with.</summary>
    private static TelegramProxy? ParseTelegramLink(string text)
    {
        var question = text.IndexOf('?', StringComparison.Ordinal);
        if (question < 0)
            return null;
        var path = text[..question].TrimEnd('/');
        var kind = path.ToLowerInvariant() switch
        {
            "tg://socks" => ProxyKind.Socks5,
            "tg://proxy" => ProxyKind.MTProxy,
            var p when p.EndsWith("t.me/socks", StringComparison.Ordinal) || p.EndsWith("telegram.me/socks", StringComparison.Ordinal) => ProxyKind.Socks5,
            var p when p.EndsWith("t.me/proxy", StringComparison.Ordinal) || p.EndsWith("telegram.me/proxy", StringComparison.Ordinal) => ProxyKind.MTProxy,
            _ => ProxyKind.None,
        };
        if (kind == ProxyKind.None)
            return null;

        var query = HttpUtility.ParseQueryString(text[(question + 1)..]);
        var server = query["server"]?.Trim();
        if (string.IsNullOrEmpty(server)
            || !int.TryParse(query["port"], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is <= 0 or > 65535)
            throw new InvalidOperationException(Texts.ProxyNotRecognized.ToString());

        if (kind == ProxyKind.Socks5)
            return Socks(server, port, query["user"], query["pass"]);

        var secret = query["secret"]?.Trim();
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException(Texts.ProxyNotRecognized.ToString());
        var url = $"https://t.me/proxy?server={Uri.EscapeDataString(server)}&port={port.ToString(CultureInfo.InvariantCulture)}&secret={Uri.EscapeDataString(secret)}";
        return new TelegramProxy(ProxyKind.MTProxy, server, port, MTProxyUrl: url);
    }

    private static TelegramProxy Socks(string host, int port, string? user, string? password) =>
        string.IsNullOrEmpty(user)
            ? new TelegramProxy(ProxyKind.Socks5, host, port)
            : new TelegramProxy(ProxyKind.Socks5, host, port, user, password ?? "");

    /// <summary><c>server</c>, <c>server:port</c>, <c>[ipv6]</c> or <c>[ipv6]:port</c>; without a port, 1080.</summary>
    private static bool SplitHostPort(string text, out string host, out int port)
    {
        host = text;
        port = DefaultSocksPort;
        string? portText = null;
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
                return false;
            host = text[1..close];
            var after = text[(close + 1)..];
            if (after.Length > 0)
            {
                if (after[0] != ':')
                    return false;
                portText = after[1..];
            }
        }
        else
        {
            var colon = text.LastIndexOf(':');
            if (colon >= 0)
            {
                host = text[..colon];
                portText = text[(colon + 1)..];
            }
        }

        if (portText is not null && (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is <= 0 or > 65535))
            return false;
        if (host.Length == 0 || host.Contains('/', StringComparison.Ordinal))
            return false;
        // A server with colons is an IPv6 address, which needs brackets: the port would be ambiguous otherwise.
        return text.StartsWith('[') || !host.Contains(':', StringComparison.Ordinal);
    }
}

/// <summary>A SOCKS5 client (RFC 1928) with the login of RFC 1929, for the connections of the Telegram client.</summary>
internal static class Socks5
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Connects to <paramref name="host"/>:<paramref name="port"/> through the proxy.</summary>
    public static async Task<TcpClient> ConnectAsync(TelegramProxy proxy, string host, int port, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        var tcp = new TcpClient();
        try
        {
            try
            {
                await tcp.ConnectAsync(proxy.Host, proxy.Port, timeout.Token);
            }
            catch (SocketException e)
            {
                throw new Socks5Exception(Texts.ProxyUnreachable(proxy.Host, proxy.Port).ToString(), e);
            }

            await HandshakeAsync(tcp.GetStream(), host, port, proxy.User, proxy.Password, timeout.Token);
            return tcp;
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            tcp.Dispose();
            throw new Socks5Exception(Texts.ProxyTimeout.ToString(), e);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Asks the proxy on <paramref name="stream"/> to connect to the target: greeting, login when
    /// <paramref name="user"/> is given and the proxy wants it, then CONNECT.
    /// </summary>
    public static async Task HandshakeAsync(Stream stream, string host, int port, string? user, string? password, CancellationToken ct)
    {
        var withLogin = !string.IsNullOrEmpty(user);
        await stream.WriteAsync(withLogin ? new byte[] { 5, 2, 0, 2 } : [5, 1, 0], ct);
        var choice = await ReadAsync(stream, 2, ct);
        if (choice[0] != 5)
            throw new Socks5Exception(Texts.ProxyNotSocks.ToString());
        switch (choice[1])
        {
            case 0:
                break;
            case 2 when withLogin:
                var name = Encoding.UTF8.GetBytes(user!);
                var secret = Encoding.UTF8.GetBytes(password ?? "");
                if (name.Length > 255 || secret.Length > 255)
                    throw new Socks5Exception(Texts.ProxyBadLogin.ToString());
                await stream.WriteAsync((byte[])[1, (byte)name.Length, .. name, (byte)secret.Length, .. secret], ct);
                var answer = await ReadAsync(stream, 2, ct);
                if (answer[1] != 0)
                    throw new Socks5Exception(Texts.ProxyBadLogin.ToString());
                break;
            default:
                // 0xFF: none of the offered ways suits the proxy; without a login it most likely wants one.
                throw new Socks5Exception((withLogin ? Texts.ProxyRefused : Texts.ProxyNeedsLogin).ToString());
        }

        byte[] address;
        if (IPAddress.TryParse(host, out var ip))
            address = [ip.AddressFamily == AddressFamily.InterNetworkV6 ? (byte)4 : (byte)1, .. ip.GetAddressBytes()];
        else
        {
            var bytes = Encoding.ASCII.GetBytes(host);
            if (bytes.Length > 255)
                throw new ArgumentException("The host name is too long for SOCKS5.", nameof(host));
            address = [3, (byte)bytes.Length, .. bytes];
        }

        await stream.WriteAsync((byte[])[5, 1, 0, .. address, (byte)(port >> 8), (byte)port], ct);
        var head = await ReadAsync(stream, 4, ct);
        if (head[0] != 5)
            throw new Socks5Exception(Texts.ProxyNotSocks.ToString());
        if (head[1] != 0)
            throw new Socks5Exception(Texts.ProxyConnectFailed(head[1]).ToString());
        var length = head[3] switch
        {
            1 => 4,
            4 => 16,
            3 => (await ReadAsync(stream, 1, ct))[0],
            _ => throw new Socks5Exception(Texts.ProxyNotSocks.ToString()),
        };
        // The address and port the proxy bound; not needed.
        await ReadAsync(stream, length + 2, ct);
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        try
        {
            await stream.ReadExactlyAsync(buffer, ct);
        }
        catch (EndOfStreamException e)
        {
            throw new Socks5Exception(Texts.ProxyClosed.ToString(), e);
        }

        return buffer;
    }
}

/// <summary>The SOCKS5 proxy refused or broke the connection; the message is for the user.</summary>
internal sealed class Socks5Exception(string message, Exception? inner = null) : IOException(message, inner);
