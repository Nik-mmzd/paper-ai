using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Issues;
using PaperAi.Core.Llm;
using PaperAi.Core.Output;
using PaperAi.Core.Paths;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Secrets;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;
using PaperAi.Plugins;

namespace PaperAi.Core.Tests.Pipeline;

/// <summary>
/// A complete pipeline on a temporary database with a fake source and a fake model.
/// The fake model reads markers from post texts: [ad], [skip], [fail], [rubric=X], [imp=N].
/// </summary>
public sealed partial class PipelineHarness : IDisposable
{
    private readonly TempDirectory _temp = new();

    public PipelineHarness()
    {
        Time = new FakeTimeProvider(Make.Now);
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Paths = new PortableAppPaths(_temp.Path, _temp.Combine("data"), _temp.Combine("out"));
        Paths.EnsureCreated();
        Settings = new JsonSettingsStore(Paths.SettingsFile, NullLogger<JsonSettingsStore>.Instance, new CultureInfo("ru-RU"));
        Db = new Database(Paths.DatabaseFile, NullLogger<Database>.Instance);
        Db.MigrateAsync(CancellationToken.None).GetAwaiter().GetResult();
        Sources = new SourceRepository(Db, Time);
        Items = new ItemRepository(Db, Time);
        Issues = new IssueRepository(Db);
        Runs = new RunRepository(Db, Time);
        Llm = new FakeLlmClient(Respond);
        var catalog = new SourceCatalog([Plugin], Paths, new MemorySecretStore(), Settings, new HttpClient(), Time, NullLoggerFactory.Instance);
        Service = new RunService(Settings, Sources, Items, Issues, Runs, catalog, FullText, new FakeLlmFactory(Llm), [Output], Time,
            NullLogger<RunService>.Instance);
    }

    public FakeTimeProvider Time { get; }
    public PortableAppPaths Paths { get; }
    public JsonSettingsStore Settings { get; }
    public Database Db { get; }
    public SourceRepository Sources { get; }
    public ItemRepository Items { get; }
    public IssueRepository Issues { get; }
    public RunRepository Runs { get; }
    public FakeSourcePlugin Plugin { get; } = new();
    public FakeFullText FullText { get; } = new();
    public FakeOutput Output { get; } = new();
    public FakeLlmClient Llm { get; }
    public RunService Service { get; }

    /// <summary>Adds a source read by the first edition.</summary>
    public Task<long> AddSourceAsync(string url, string name, params NewsItem[] items) =>
        AddSourceAsync([Edition.MainId], url, name, items);

    /// <summary>Adds a source read by the given editions.</summary>
    public async Task<long> AddSourceAsync(IReadOnlyCollection<string> editions, string url, string name, params NewsItem[] items)
    {
        Plugin.Items[url] = items.ToList();
        return await Sources.AddAsync("fake", name, new SettingsValues(new Dictionary<string, string?> { ["url"] = url }), editions, CancellationToken.None);
    }

    /// <summary>Changes the settings and saves them.</summary>
    public void ChangeSettings(Action<AppSettings> change)
    {
        var settings = Settings.Get();
        change(settings);
        Settings.SaveAsync(settings, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>The first edition as saved.</summary>
    public Edition Main => Settings.Get().Editions[0];

    public Task<RunOutcome> RunAsync(RunOptions? options = null) =>
        Service.RunAsync(options ?? new RunOptions(RunTrigger.Cli), null, CancellationToken.None);

    /// <summary>Rubric name the fake composer returns as <c>rubric_title</c>; <c>null</c> leaves the field out.</summary>
    public Func<string, string?> RubricTitle { get; set; } = _ => null;

    private string Respond(LlmRequest request)
    {
        if (request.SchemaName == "post_analysis")
        {
            var text = request.User;
            if (text.Contains("[fail]", StringComparison.Ordinal))
                return "I refuse to answer in JSON.";
            var verdict = text.Contains("[ad]", StringComparison.Ordinal) ? "ad" : text.Contains("[skip]", StringComparison.Ordinal) ? "skip" : "keep";
            var rubric = Marker().Match(text) is { Success: true } m ? m.Groups[1].Value : "Разное";
            var imp = Importance().Match(text) is { Success: true } i ? int.Parse(i.Groups[1].Value, CultureInfo.InvariantCulture) : 3;
            var title = TitleLine().Match(text) is { Success: true } t ? t.Groups[1].Value.Trim() : "Без заголовка";
            return JsonSerializer.Serialize(new { verdict, rubric, title, summary = "Пересказ: " + title, importance = imp });
        }

        // Composition: one note per post, keeping its title.
        var notes = new List<object>();
        foreach (Match post in ComposedPost().Matches(request.User))
        {
            notes.Add(new
            {
                ids = new[] { int.Parse(post.Groups[1].Value, CultureInfo.InvariantCulture) },
                title = post.Groups[3].Value.Trim(),
                text = "Заметка о событии.",
                importance = int.Parse(post.Groups[2].Value, CultureInfo.InvariantCulture),
            });
        }

        var composedRubric = RubricInPrompt().Match(request.System).Groups[1].Value;
        return RubricTitle(composedRubric) is { } translated
            ? JsonSerializer.Serialize(new { rubric_title = translated, notes })
            : JsonSerializer.Serialize(new { notes });
    }

    public void Dispose() => _temp.Dispose();

    [GeneratedRegex("rubric \"([^\"]+)\"")]
    private static partial Regex RubricInPrompt();

    [GeneratedRegex(@"\[rubric=([^\]]+)\]")]
    private static partial Regex Marker();

    [GeneratedRegex(@"\[imp=(\d)\]")]
    private static partial Regex Importance();

    [GeneratedRegex(@"^Title: (.+)$", RegexOptions.Multiline)]
    private static partial Regex TitleLine();

    [GeneratedRegex(@"^\[(\d+)\] importance (\d)[^\n]*\nTitle: ([^\n]+)", RegexOptions.Multiline)]
    private static partial Regex ComposedPost();
}

public sealed class FakeFullText : IFullTextFetcher
{
    public Dictionary<string, string?> Pages { get; } = new();
    public HashSet<string> Blocked { get; } = [];
    public List<string> Requests { get; } = [];

    public Task<FullTextResult> FetchAsync(string url, IReadOnlyList<string> exclude, CancellationToken ct)
    {
        lock (Requests)
            Requests.Add(url);
        if (Blocked.Contains(url))
            return Task.FromResult(FullTextResult.Blocked);
        return Pages.TryGetValue(url, out var text)
            ? Task.FromResult(text is null ? FullTextResult.NoArticle : new FullTextResult(FullTextOutcome.Ok, text))
            : throw new HttpRequestException("offline");
    }
}

public sealed class FakeOutput : IIssueOutput
{
    public List<(long Id, IssueData Issue)> Written { get; } = [];

    public List<string> Editions { get; } = [];

    public string Id => "fake";

    public bool IsEnabled(Edition edition, RunTrigger trigger) => true;

    public Task<string> WriteAsync(long issueId, IssueData issue, Edition edition, CancellationToken ct)
    {
        Written.Add((issueId, issue));
        Editions.Add(edition.Id);
        return Task.FromResult($"fake://{issueId}");
    }
}

internal static class StringExtensions
{
    public static string Repeat(this string s, int n) => new StringBuilder().Insert(0, s, n).ToString();
}
