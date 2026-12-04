using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram.Tests;

public sealed class TelegramPluginTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly TgChannel News = new(1001, 77, "Новости дня", "newsday", true);

    private readonly FakeHost _host = new();
    private readonly FakeGateway _gateway = new() { Account = "Иван (@ivan)" };
    private readonly TelegramSourcePlugin _plugin;
    private int _created;

    public TelegramPluginTests()
    {
        _plugin = new TelegramSourcePlugin((_, _, _, _, _, _) =>
        {
            _created++;
            return Task.FromResult<ITelegramGateway>(_gateway);
        });
        _plugin.InitializeAsync(_host, CancellationToken.None).GetAwaiter().GetResult();
        _host.SecretValues.Values["api_hash"] = "hash";
        _host.SecretValues.Values["session"] = Convert.ToBase64String([1, 2, 3]);
        _gateway.Mine.Add(News);
    }

    private static TgMessage Msg(int id, string text, int minutesAgo = 0, int? reply = null, long? album = null, bool service = false,
        params string[] links) => new(id, Now.AddMinutes(-minutesAgo + id * 0.001), text, links, reply, album, service);

    private Task<FetchResult> FetchAsync(string? cursor = null, int hours = 24, int max = 100, int depth = 3) =>
        _plugin.FetchAsync(new SourceConfig(1, "news", new SettingsValues([new("channel", "@newsday")])),
            new FetchRequest(cursor, Now.AddHours(-hours), max, depth), CancellationToken.None);

    [Fact]
    public async Task Default_keys_of_the_build_are_used_until_the_user_enters_own_ones()
    {
        var used = new List<(int, string)>();
        var host = new FakeHost();
        host.Settings.Remove("api_id");
        host.SecretValues.Values["session"] = Convert.ToBase64String([1, 2, 3]);
        var plugin = new TelegramSourcePlugin((id, hash, _, _, _, _) =>
        {
            used.Add((id, hash));
            return Task.FromResult<ITelegramGateway>(_gateway);
        }, (777, "built-in"));
        await plugin.InitializeAsync(host, CancellationToken.None);

        Assert.All(plugin.PluginSettings.Fields.Where(f => f.Key is "api_id" or "api_hash"), f => Assert.False(f.Required));
        Assert.Equal(AuthStatus.Authorized, (await plugin.GetAuthStateAsync(CancellationToken.None)).Status);

        host.Settings["api_id"] = "12345";
        host.SecretValues.Values["api_hash"] = "own";
        await plugin.GetAuthStateAsync(CancellationToken.None);

        Assert.Equal([(777, "built-in"), (12345, "own")], used);
    }

    [Fact]
    public void Without_default_keys_both_fields_are_required() =>
        Assert.All(_plugin.PluginSettings.Fields.Where(f => f.Key is "api_id" or "api_hash"), f => Assert.True(f.Required));

    [Theory]
    [InlineData("@durov", "durov", null)]
    [InlineData("durov", "durov", null)]
    [InlineData("https://t.me/durov", "durov", null)]
    [InlineData("t.me/s/durov", "durov", null)]
    [InlineData("https://t.me/durov/123?single", "durov", null)]
    [InlineData("https://t.me/c/1234567890/55", null, 1234567890L)]
    [InlineData("-1001234567890", null, 1234567890L)]
    [InlineData("1234567890", null, 1234567890L)]
    public void Channel_references(string text, string? username, long? id)
    {
        var reference = ChannelReference.Parse(text);

        Assert.NotNull(reference);
        Assert.Equal(username, reference.Value.Username);
        Assert.Equal(id, reference.Value.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("@ab")]
    [InlineData("not a channel")]
    [InlineData("https://example.com/durov")]
    public void Not_channel_references(string text) => Assert.Null(ChannelReference.Parse(text));

    [Fact]
    public void Albums_become_one_post_and_empty_or_service_messages_are_skipped()
    {
        var items = Posts.Build(News,
        [
            Msg(10, "", album: 5, links: "https://a.example/1"),
            Msg(11, "Подпись альбома", album: 5, links: "https://a.example/2"),
            Msg(12, "", album: 5),
            Msg(13, "Закреплено", service: true),
            Msg(14, "   "),
            Msg(15, "Обычный пост", reply: 11),
        ]);

        Assert.Equal(2, items.Count);
        var album = items.Single(i => i.ExternalId == "10");
        Assert.Equal("Подпись альбома", album.Text);
        Assert.Equal(["https://a.example/1", "https://a.example/2"], album.Links);
        Assert.Equal("https://t.me/newsday/10", album.Url);
        Assert.Equal("11", items.Single(i => i.ExternalId == "15").ReplyToExternalId);
        Assert.Equal("https://t.me/c/1001/7", Posts.MessageUrl(News with { Username = null }, 7));
    }

    [Fact]
    public async Task Fetch_pages_through_the_window_and_remembers_the_newest_message()
    {
        _gateway.History[News.Id] = Enumerable.Range(1, 250).Select(i => Msg(i, $"Пост {i}", minutesAgo: (250 - i) * 10)).ToList();

        var first = await FetchAsync(hours: 24, max: 1000);
        Assert.Equal(Enumerable.Range(106, 145).Select(i => i.ToString()).ToHashSet(), first.Items.Select(i => i.ExternalId).ToHashSet());
        Assert.Equal(250, TelegramCursor.Read(first.NewCursor, News.Id));

        _gateway.History[News.Id].Add(Msg(251, "Свежий"));
        var second = await FetchAsync(first.NewCursor);
        Assert.Equal(["251"], second.Items.Select(i => i.ExternalId));

        var nothing = await FetchAsync(second.NewCursor);
        Assert.Empty(nothing.Items);
        Assert.Equal(251, TelegramCursor.Read(nothing.NewCursor, News.Id));
        Assert.Equal(0, TelegramCursor.Read(nothing.NewCursor, 999));
    }

    [Fact]
    public async Task Fetch_keeps_the_freshest_posts_within_the_limit()
    {
        _gateway.History[News.Id] = Enumerable.Range(1, 30).Select(i => Msg(i, $"Пост {i}")).ToList();

        var result = await FetchAsync(max: 5);

        Assert.Equal(["30", "29", "28", "27", "26"], result.Items.Select(i => i.ExternalId));
    }

    [Fact]
    public async Task A_period_in_the_past_starts_at_its_end()
    {
        // A post every 10 minutes for 17 days; the period is a day that ended a day ago.
        _gateway.History[News.Id] = Enumerable.Range(1, 2500).Select(i => Msg(i, $"Пост {i}", minutesAgo: (2500 - i) * 10)).ToList();
        var end = Now.AddDays(-1);

        var result = await _plugin.FetchAsync(new SourceConfig(1, "news", new SettingsValues([new("channel", "@newsday")])),
            new FetchRequest(null, end.AddDays(-1), 5, 0) { NotAfter = end }, CancellationToken.None);

        // Message 2355 is the last one sent before the end of the period; the newer ones are not even read.
        Assert.Equal(["2355", "2354", "2353", "2352", "2351"], result.Items.Select(i => i.ExternalId));
        Assert.Equal(1, _gateway.HistoryCalls);
    }

    [Fact]
    public async Task Replies_bring_their_older_posts_as_context_up_to_the_depth()
    {
        _gateway.History[News.Id] =
        [
            Msg(1, "Корень", minutesAgo: 60 * 48),
            Msg(2, "Ответ на корень", minutesAgo: 60 * 47, reply: 1),
            Msg(3, "Ответ на ответ", minutesAgo: 60 * 46, reply: 2),
            Msg(4, "Новый ответ", minutesAgo: 10, reply: 3),
        ];

        var deep = await FetchAsync(depth: 3);
        var shallow = await FetchAsync(depth: 1);

        Assert.Equal(["4"], deep.Items.Where(i => !i.ContextOnly).Select(i => i.ExternalId));
        Assert.Equal(["1", "2", "3"], deep.Items.Where(i => i.ContextOnly).Select(i => i.ExternalId).Order());
        Assert.Equal(["3"], shallow.Items.Where(i => i.ContextOnly).Select(i => i.ExternalId));
    }

    [Fact]
    public async Task Short_flood_waits_are_waited_out()
    {
        _gateway.History[News.Id] = [Msg(1, "Пост")];
        _gateway.Failures.Enqueue(new TelegramApiException("FLOOD_WAIT", 0));

        var result = await FetchAsync();

        Assert.Single(result.Items);
        Assert.Contains(_host.Log, l => l.Contains("wait", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fetch_needs_a_signed_in_session()
    {
        _gateway.Account = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => FetchAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in _plugin.SearchSourcesAsync("news", CancellationToken.None))
            {
            }
        });
    }

    [Fact]
    public async Task Unknown_ids_and_usernames_are_explained()
    {
        var byId = _plugin.FetchAsync(new SourceConfig(1, "x", new SettingsValues([new("channel", "555")])),
            new FetchRequest(null, Now.AddDays(-1), 10, 0), CancellationToken.None);
        var byName = _plugin.FetchAsync(new SourceConfig(1, "x", new SettingsValues([new("channel", "@missing_one")])),
            new FetchRequest(null, Now.AddDays(-1), 10, 0), CancellationToken.None);

        Assert.Contains("unknown to this account", (await Assert.ThrowsAsync<InvalidOperationException>(() => byId)).Message, StringComparison.Ordinal);
        Assert.Contains("not found", (await Assert.ThrowsAsync<InvalidOperationException>(() => byName)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sign_in_step_by_step()
    {
        _gateway.LoginScript.Enqueue(LoginNeed.Code);
        _gateway.LoginScript.Enqueue(LoginNeed.Code);
        _gateway.LoginScript.Enqueue(LoginNeed.Password);
        _gateway.LoginScript.Enqueue(LoginNeed.Nothing);

        var phone = await _plugin.ContinueAuthAsync(null, CancellationToken.None);
        Assert.False(_host.SecretValues.Values.ContainsKey("session"));
        var code = await _plugin.ContinueAuthAsync("+79991234567", CancellationToken.None);
        var again = await _plugin.ContinueAuthAsync("00000", CancellationToken.None);
        var password = await _plugin.ContinueAuthAsync("12345", CancellationToken.None);
        var done = await _plugin.ContinueAuthAsync("secret", CancellationToken.None);

        Assert.Equal((AuthStepKind.Input, false), (phone.Kind, phone.IsSecret));
        Assert.Contains("+79991234567", phone.Prompt!.Get(System.Globalization.CultureInfo.GetCultureInfo("ru")), StringComparison.Ordinal);
        Assert.Equal(AuthStepKind.Input, code.Kind);
        Assert.Equal((AuthStepKind.Input, "Код неверный. Попробуйте ещё раз."), (again.Kind, again.Message?.Get(System.Globalization.CultureInfo.GetCultureInfo("ru"))));
        Assert.True(password.IsSecret);
        Assert.Equal(AuthStepKind.Done, done.Kind);
        Assert.Equal(["+79991234567", "00000", "12345", "secret"], _gateway.LoginAnswers);
    }

    [Fact]
    public async Task A_refused_phone_number_starts_over_with_a_new_client()
    {
        _gateway.LoginScript.Enqueue(new TelegramApiException("PHONE_NUMBER_INVALID"));

        await _plugin.ContinueAuthAsync(null, CancellationToken.None);
        var again = await _plugin.ContinueAuthAsync("12", CancellationToken.None);

        Assert.Equal(AuthStepKind.Input, again.Kind);
        Assert.NotNull(again.Message);
        Assert.Equal(2, _created);
    }

    [Fact]
    public async Task Sign_in_and_state_need_the_keys()
    {
        _host.SecretValues.Values.Remove("api_hash");

        var step = await _plugin.ContinueAuthAsync(null, CancellationToken.None);
        var state = await _plugin.GetAuthStateAsync(CancellationToken.None);

        Assert.Equal(AuthStepKind.Failed, step.Kind);
        Assert.Equal(AuthStatus.Required, state.Status);
        Assert.Equal(0, _created);
    }

    [Fact]
    public async Task Signed_in_state_shows_the_account()
    {
        var state = await _plugin.GetAuthStateAsync(CancellationToken.None);

        Assert.Equal(new AuthState(AuthStatus.Authorized, "Иван (@ivan)"), state);
    }

    [Fact]
    public async Task Search_lists_subscriptions_first_then_public_channels()
    {
        _gateway.Public.Add(new TgChannel(2002, 1, "Новости мира", "worldnews", true));
        _gateway.Public.Add(new TgChannel(3003, 1, "Новости чата", "newschat", false));

        var found = new List<SourceCandidate>();
        await foreach (var c in _plugin.SearchSourcesAsync("новости", CancellationToken.None))
            found.Add(c);

        Assert.Equal(["Новости дня", "Новости мира"], found.Select(c => c.Title));
        Assert.Equal("@newsday", found[0].Settings.Get("channel"));
        Assert.Equal("@worldnews", found[1].Settings.Get("channel"));
    }

    [Fact]
    public async Task Resolved_usernames_are_remembered()
    {
        var other = new TgChannel(2002, 1, "Мир", "worldnews", true);
        _gateway.Public.Add(other);
        _gateway.History[other.Id] = [Msg(1, "Пост")];
        var source = new SourceConfig(2, "world", new SettingsValues([new("channel", "https://t.me/worldnews")]));

        await _plugin.FetchAsync(source, new FetchRequest(null, Now.AddDays(-1), 10, 0), CancellationToken.None);
        await _plugin.FetchAsync(source, new FetchRequest(null, Now.AddDays(-1), 10, 0), CancellationToken.None);

        Assert.Equal(1, _gateway.ResolveCalls);
    }
}
