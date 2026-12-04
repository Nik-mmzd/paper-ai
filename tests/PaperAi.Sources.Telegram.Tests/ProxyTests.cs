using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram.Tests;

public sealed class ProxyTests
{
    [Fact]
    public async Task Socks5_without_a_login_connects_to_an_ip_address()
    {
        var stream = new ScriptedStream([5, 0], [5, 0, 0, 1, 10, 0, 0, 1, 0x04, 0x38]);

        await Socks5.HandshakeAsync(stream, "149.154.167.50", 443, null, null, CancellationToken.None);

        Assert.Equal([5, 1, 0, 5, 1, 0, 1, 149, 154, 167, 50, 1, 187], stream.Written);
    }

    [Fact]
    public async Task Socks5_signs_in_with_the_login_and_password()
    {
        var stream = new ScriptedStream([5, 2], [1, 0], [5, 0, 0, 3, 4, (byte)'h', (byte)'o', (byte)'s', (byte)'t', 0, 80]);

        await Socks5.HandshakeAsync(stream, "2001:67c:4e8:f004::a", 443, "ivan", "пароль", CancellationToken.None);

        var password = "пароль"u8.ToArray();
        byte[] expected =
        [
            5, 2, 0, 2,
            1, 4, (byte)'i', (byte)'v', (byte)'a', (byte)'n', (byte)password.Length, .. password,
            5, 1, 0, 4, 0x20, 0x01, 0x06, 0x7c, 0x04, 0xe8, 0xf0, 0x04, 0, 0, 0, 0, 0, 0, 0, 0x0a, 1, 187,
        ];
        Assert.Equal(expected, stream.Written);
    }

    [Fact]
    public async Task Socks5_sends_a_host_name_as_it_is()
    {
        var stream = new ScriptedStream([5, 0], [5, 0, 0, 1, 0, 0, 0, 0, 0, 0]);

        await Socks5.HandshakeAsync(stream, "venus.web.telegram.org", 443, null, null, CancellationToken.None);

        Assert.Equal([5, 1, 0, 3, 22, .. "venus.web.telegram.org"u8.ToArray(), 1, 187], stream.Written[3..]);
    }

    [Theory]
    [InlineData(null, new byte[] { 5, 0xFF }, "needs login")]
    [InlineData("ivan", new byte[] { 5, 0xFF }, "refused")]
    [InlineData("ivan", new byte[] { 5, 2, 1, 1 }, "bad login")]
    [InlineData(null, new byte[] { 5, 0, 5, 5, 0, 1 }, "connect failed")]
    [InlineData(null, new byte[] { 0x48, 0x54 }, "not socks")]
    [InlineData(null, new byte[] { 5 }, "closed")]
    public async Task Socks5_refusals_are_explained(string? user, byte[] answers, string why)
    {
        var stream = new ScriptedStream(answers);

        var e = await Assert.ThrowsAsync<Socks5Exception>(() =>
            Socks5.HandshakeAsync(stream, "149.154.167.50", 443, user, "secret", CancellationToken.None));

        var expected = why switch
        {
            "needs login" => Texts.ProxyNeedsLogin,
            "refused" => Texts.ProxyRefused,
            "bad login" => Texts.ProxyBadLogin,
            "connect failed" => Texts.ProxyConnectFailed(5),
            "not socks" => Texts.ProxyNotSocks,
            _ => Texts.ProxyClosed,
        };
        Assert.Equal(expected.ToString(), e.Message);
    }

    [Theory]
    [InlineData(null, "none", "", 0, null, null, null)]
    [InlineData("   ", "none", "", 0, null, null, null)]
    [InlineData("socks5://proxy.example.com:1080", "socks5", "proxy.example.com", 1080, null, null, null)]
    [InlineData(" SOCKS5://proxy.example.com/ ", "socks5", "proxy.example.com", 1080, null, null, null)]
    [InlineData("socks://ivan:secret@1.2.3.4:9050", "socks5", "1.2.3.4", 9050, "ivan", "secret", null)]
    [InlineData("socks5h://ivan@proxy.example.com:1080", "socks5", "proxy.example.com", 1080, "ivan", "", null)]
    [InlineData("socks5://iv%40an:p@ss:w@rd@proxy.example.com:1080", "socks5", "proxy.example.com", 1080, "iv@an", "p@ss:w@rd", null)]
    [InlineData("socks5://[2001:db8::1]:1080", "socks5", "2001:db8::1", 1080, null, null, null)]
    [InlineData("https://t.me/socks?server=proxy.example.com&port=1080&user=ivan&pass=secret", "socks5", "proxy.example.com", 1080, "ivan", "secret", null)]
    [InlineData("tg://socks?server=1.2.3.4&port=9050", "socks5", "1.2.3.4", 9050, null, null, null)]
    [InlineData("https://t.me/proxy?server=proxy.example.com&port=443&secret=ee00ff", "mtproxy", "proxy.example.com", 443, null, null, "https://t.me/proxy?server=proxy.example.com&port=443&secret=ee00ff")]
    [InlineData("t.me/proxy?server=1.2.3.4&port=8443&secret=dd11", "mtproxy", "1.2.3.4", 8443, null, null, "https://t.me/proxy?server=1.2.3.4&port=8443&secret=dd11")]
    [InlineData("tg://proxy?secret=abc&port=1&server=x", "mtproxy", "x", 1, null, null, "https://t.me/proxy?server=x&port=1&secret=abc")]
    [InlineData("https://telegram.me/proxy/?server=x&port=443&secret=ee", "mtproxy", "x", 443, null, null, "https://t.me/proxy?server=x&port=443&secret=ee")]
    public void Proxies_are_read_from_one_text(string? text, string kind, string host, int port, string? user, string? password, string? url)
    {
        var expected = kind switch
        {
            "socks5" => new TelegramProxy(ProxyKind.Socks5, host, port, user, password),
            "mtproxy" => new TelegramProxy(ProxyKind.MTProxy, host, port, MTProxyUrl: url),
            _ => TelegramProxy.None,
        };

        Assert.Equal(expected, TelegramProxy.Parse(text));
    }

    [Theory]
    [InlineData("proxy.example.com:1080")]
    [InlineData("http://proxy.example.com:8080")]
    [InlineData("socks5://proxy.example.com:0")]
    [InlineData("socks5://proxy.example.com:99999")]
    [InlineData("socks5://2001:db8::1")]
    [InlineData("socks5://ivan:secret@")]
    [InlineData("https://t.me/proxy?server=proxy.example.com&port=443")]
    [InlineData("https://t.me/socks?server=proxy.example.com")]
    [InlineData("https://t.me/durov?start=1")]
    public void Texts_that_are_not_proxies_are_explained(string text)
    {
        var e = Assert.Throws<InvalidOperationException>(() => TelegramProxy.Parse(text));

        Assert.Equal(Texts.ProxyNotRecognized.ToString(), e.Message);
    }

    [Fact]
    public void The_password_and_the_secret_stay_out_of_the_text()
    {
        Assert.Equal("SOCKS5 proxy.example.com:1080", TelegramProxy.Parse("socks5://ivan:hunter2@proxy.example.com:1080").ToString());
        Assert.Equal("SOCKS5 [2001:db8::1]:1080", TelegramProxy.Parse("socks5://[2001:db8::1]").ToString());
        Assert.Equal("MTProxy x:443", TelegramProxy.Parse("tg://proxy?server=x&port=443&secret=ee00ff").ToString());
    }

    [Fact]
    public async Task A_new_proxy_makes_a_new_client_and_shows_in_the_state()
    {
        var used = new List<TelegramProxy>();
        var host = new FakeHost();
        host.SecretValues.Values["api_hash"] = "hash";
        host.SecretValues.Values["session"] = Convert.ToBase64String([1, 2, 3]);
        var plugin = new TelegramSourcePlugin((_, _, proxy, _, _, _) =>
        {
            used.Add(proxy);
            return Task.FromResult<ITelegramGateway>(new FakeGateway { Account = "Иван" });
        });
        await plugin.InitializeAsync(host, CancellationToken.None);

        Assert.Equal("Иван", (await plugin.GetAuthStateAsync(CancellationToken.None)).Account);
        host.SecretValues.Values["proxy"] = "socks5://proxy.example.com:1080";
        await plugin.GetAuthStateAsync(CancellationToken.None);
        await plugin.GetAuthStateAsync(CancellationToken.None);
        host.SecretValues.Values["proxy"] = "socks5://ivan:hunter2@proxy.example.com:1080";
        var state = await plugin.GetAuthStateAsync(CancellationToken.None);

        Assert.Equal(
            [TelegramProxy.None, new TelegramProxy(ProxyKind.Socks5, "proxy.example.com", 1080), new TelegramProxy(ProxyKind.Socks5, "proxy.example.com", 1080, "ivan", "hunter2")],
            used);
        Assert.Equal(Texts.ThroughProxy("Иван", "SOCKS5 proxy.example.com:1080").ToString(), state.Account);
        Assert.Contains(host.Log, line => line.Contains("SOCKS5 proxy.example.com:1080", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Log, line => line.Contains("hunter2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_proxy_that_cannot_be_read_stops_the_connection()
    {
        var host = new FakeHost();
        host.SecretValues.Values["api_hash"] = "hash";
        host.SecretValues.Values["session"] = Convert.ToBase64String([1, 2, 3]);
        host.SecretValues.Values["proxy"] = "proxy.example.com:1080";
        var created = 0;
        var plugin = new TelegramSourcePlugin((_, _, _, _, _, _) =>
        {
            created++;
            return Task.FromResult<ITelegramGateway>(new FakeGateway { Account = "Иван" });
        });
        await plugin.InitializeAsync(host, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => plugin.GetAuthStateAsync(CancellationToken.None));
        Assert.Equal(0, created);
    }

    [Fact]
    public void The_proxy_is_one_secret_field()
    {
        var field = Assert.Single(new TelegramSourcePlugin().PluginSettings.Fields, f => f.Key == "proxy");

        Assert.Equal(SettingKind.Secret, field.Kind);
        Assert.False(field.Required);
    }

    /// <summary>A proxy in memory: hands out the answers one after another and keeps what was written to it.</summary>
    private sealed class ScriptedStream(params byte[][] answers) : Stream
    {
        private readonly MemoryStream _answers = new(answers.SelectMany(a => a).ToArray());
        private readonly MemoryStream _written = new();

        public byte[] Written => _written.ToArray();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _answers.Read(buffer, offset, count);

        public override void Write(byte[] buffer, int offset, int count) => _written.Write(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
