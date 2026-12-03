using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PaperAi.Core.Llm;
using PaperAi.Core.Storage;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests;

/// <summary>A scripted model: answers come from a function of the request.</summary>
public sealed class FakeLlmClient(Func<LlmRequest, string> respond) : ILlmClient
{
    public ConcurrentQueue<LlmRequest> Requests { get; } = new();

    public string Model { get; init; } = "fake";

    public PaperAi.Core.Llm.ModelPrice? Price { get; set; }

    /// <summary>Cost reported with every answer.</summary>
    public decimal? CostPerAnswer { get; set; }

    public Func<LlmRequest, Exception?> Fail { get; set; } = _ => null;

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Requests.Enqueue(request);
        if (Fail(request) is { } e)
            throw e;
        return Task.FromResult(new LlmResponse(respond(request), 100, 20, CostPerAnswer ?? Price?.Cost(100, 20)));
    }

    public int AnalysisCalls => Requests.Count(r => r.SchemaName == "post_analysis");
    public int CompositionCalls => Requests.Count(r => r.SchemaName == "rubric_notes");
}

public sealed class FakeLlmFactory(ILlmClient client) : ILlmClientFactory
{
    public Task<ILlmClient> CreateAsync(string profileName, Settings.ModelProfile profile, AdaptiveLimiter limiter, CancellationToken ct) =>
        Task.FromResult(client);
}

/// <summary>A source plugin serving items from a list per source address.</summary>
public sealed class FakeSourcePlugin : ISourcePlugin
{
    public Dictionary<string, List<NewsItem>> Items { get; } = new();
    public HashSet<string> Broken { get; } = [];
    public List<FetchRequest> Requests { get; } = [];

    public PluginInfo Info { get; } = new("fake", "Fake", "1.0");
    public SettingsSchema PluginSettings => SettingsSchema.Empty;
    public SettingsSchema SourceSettings { get; } = new([new SettingField("url", SettingKind.Url, "Address")]);

    public Task InitializeAsync(IPluginHost host, CancellationToken ct) => Task.CompletedTask;
    public Task<AuthState> GetAuthStateAsync(CancellationToken ct) => Task.FromResult(AuthState.NotRequired);
    public Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct) => Task.FromResult(AuthStep.Done());

    public async IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct)
    {
        lock (Requests)
            Requests.Add(request);
        var url = source.Settings.Get("url")!;
        if (Broken.Contains(url))
            throw new HttpRequestException("boom");
        var items = Items.GetValueOrDefault(url, []).Where(i => i.PublishedAt >= request.NotBefore).ToList();
        var cursor = items.Count > 0 ? items.Max(i => i.PublishedAt).ToString("o") : null;
        return Task.FromResult(new FetchResult(items, cursor));
    }
}

public static class Make
{
    public static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    public static NewsItem News(string id, DateTimeOffset at, string text, string? title = null, string? url = null,
        IReadOnlyList<string>? links = null, string? replyTo = null, bool contextOnly = false, bool needsFullText = false) =>
        new(id, at, url, title, text, links ?? [], replyTo, contextOnly, needsFullText);

    public static StoredItem Item(long id, string text, string? replyTo = null, string? url = null, IReadOnlyList<string>? links = null,
        long sourceId = 1, DateTimeOffset? at = null, string? title = null) => new()
    {
        Id = id,
        SourceId = sourceId,
        ExternalId = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Text = text,
        Title = title,
        ReplyToExternalId = replyTo,
        Url = url,
        Links = links ?? [],
        PublishedAt = at ?? Now.AddMinutes(id),
    };
}
