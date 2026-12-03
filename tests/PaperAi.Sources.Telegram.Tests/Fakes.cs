using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram.Tests;

internal sealed class MemorySecrets : ISecretStore
{
    public Dictionary<string, string> Values { get; } = new();

    public Task<string?> GetAsync(string name, CancellationToken ct) => Task.FromResult(Values.GetValueOrDefault(name));

    public Task SetAsync(string name, string? value, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(value))
            Values.Remove(name);
        else
            Values[name] = value;
        return Task.CompletedTask;
    }
}

internal sealed class FakeHost : IPluginHost
{
    public string DataDirectory => Path.GetTempPath();
    public MemorySecrets SecretValues { get; } = new();
    public ISecretStore Secrets => SecretValues;
    public List<string> Log { get; } = [];
    public IPluginLogger Logger => new ListLogger(Log);
    public HttpClient HttpClient { get; } = new();
    public TimeProvider TimeProvider => TimeProvider.System;
    public Dictionary<string, string?> Settings { get; } = new() { ["api_id"] = "12345" };
    public SettingsValues GetPluginSettings() => new(Settings);

    private sealed class ListLogger(List<string> log) : IPluginLogger
    {
        public void Log(PluginLogLevel level, string message, Exception? exception = null) => log.Add(message);
    }
}

/// <summary>Telegram in memory: channels, their messages, a scripted sign-in.</summary>
internal sealed class FakeGateway : ITelegramGateway
{
    public List<TgChannel> Mine { get; } = [];
    public List<TgChannel> Public { get; } = [];
    public Dictionary<long, List<TgMessage>> History { get; } = new();
    public string? Account { get; set; }
    public Queue<object> LoginScript { get; } = new();
    public List<string> LoginAnswers { get; } = [];
    public int ResolveCalls { get; private set; }
    public Queue<TelegramApiException> Failures { get; } = new();
    public byte[]? SessionAtStart { get; init; }

    public Task<LoginNeed> LoginAsync(string answer, CancellationToken ct)
    {
        LoginAnswers.Add(answer);
        return LoginScript.Dequeue() switch
        {
            TelegramApiException e => throw e,
            LoginNeed need => Task.FromResult(need),
            var other => throw new InvalidOperationException(other.ToString()),
        };
    }

    public Task<string?> GetAccountAsync(CancellationToken ct) => Task.FromResult(Account);

    public Task<IReadOnlyList<TgChannel>> GetMyChannelsAsync(CancellationToken ct) => Result<TgChannel>(Mine);

    public Task<IReadOnlyList<TgChannel>> SearchAsync(string query, CancellationToken ct) =>
        Result<TgChannel>(Public.Where(c => c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<TgChannel?> ResolveAsync(string username, CancellationToken ct)
    {
        ResolveCalls++;
        ThrowQueued();
        return Task.FromResult(Public.Concat(Mine).FirstOrDefault(c => string.Equals(c.Username, username, StringComparison.OrdinalIgnoreCase)));
    }

    public int HistoryCalls { get; private set; }

    public Task<IReadOnlyList<TgMessage>> GetHistoryAsync(TgChannel channel, int offsetId, DateTimeOffset? offsetDate, int minId, int limit, CancellationToken ct)
    {
        HistoryCalls++;
        return Result<TgMessage>(History.GetValueOrDefault(channel.Id, [])
            .Where(m => m.Id > minId && (offsetId == 0 || m.Id < offsetId) && (offsetDate is null || m.Date < offsetDate))
            .OrderByDescending(m => m.Id).Take(limit).ToList());
    }

    public Task<IReadOnlyList<TgMessage>> GetMessagesAsync(TgChannel channel, IReadOnlyList<int> ids, CancellationToken ct) =>
        Result<TgMessage>(History.GetValueOrDefault(channel.Id, []).Where(m => ids.Contains(m.Id)).ToList());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<IReadOnlyList<T>> Result<T>(List<T> items)
    {
        ThrowQueued();
        return Task.FromResult<IReadOnlyList<T>>(items);
    }

    private void ThrowQueued()
    {
        if (Failures.TryDequeue(out var e))
            throw e;
    }
}
