using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Issues;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Tests.Issues;

/// <summary>Shared setup for template tests: sample issues, a Moscow-time clock and a renderer over a temp data folder.</summary>
internal static class IssueTestKit
{
    public static readonly TimeZoneInfo Msk = TimeZoneInfo.CreateCustomTimeZone("Test/MSK", TimeSpan.FromHours(3), "MSK", "MSK");

    private static readonly JsonSerializerOptions SampleJson = new(JsonSerializerDefaults.Web);

    /// <summary>Loads <c>Samples/issue-sample.{language}.json</c>.</summary>
    public static IssueData LoadSample(string language)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", $"issue-sample.{language}.json");
        return JsonSerializer.Deserialize<IssueData>(File.ReadAllText(path), SampleJson)
               ?? throw new InvalidOperationException($"Sample {path} is empty.");
    }

    /// <summary>A clock in Moscow time.</summary>
    public static TimeProvider MskClock()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 6, 0, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(Msk);
        return clock;
    }

    /// <summary>Paths with the bundled templates of the build output and a data folder in <paramref name="temp"/>.</summary>
    public static PortableAppPaths Paths(TempDirectory temp, string? appDirectory = null) =>
        new(appDirectory ?? AppContext.BaseDirectory, temp.Combine("data"), temp.Combine("out"));

    public static IssueSettings Layout(string paper = "A4", int scale = 100, string publication = "") =>
        new() { PaperSize = paper, FontScalePercent = scale, PublicationNames = publication.Length > 0 ? [publication] : [] };

    public static IssueRenderer Renderer(IAppPaths paths, ILogger<TemplateCatalog>? catalogLogger = null) =>
        new(
            paths,
            new TemplateCatalog(paths, catalogLogger ?? NullLogger<TemplateCatalog>.Instance),
            MskClock(),
            NullLogger<IssueRenderer>.Instance);

    /// <summary>Writes a user template folder with a manifest and the given files.</summary>
    public static string WriteUserTemplate(IAppPaths paths, string id, string manifest, params (string Path, string Content)[] files)
    {
        var folder = Path.Combine(paths.UserTemplatesDirectory, id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, TemplateCatalog.ManifestFileName), manifest);
        foreach (var (relative, content) in files)
        {
            var full = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        return folder;
    }

    public const string HtmlManifest = """{ "name": { "en": "Mini", "ru": "Мини" }, "format": "html", "entry": "template.html" }""";
}

/// <summary>Collects log entries for assertions.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception)));
}
