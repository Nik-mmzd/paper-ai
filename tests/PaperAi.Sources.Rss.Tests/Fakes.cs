using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Plugins;

namespace PaperAi.Sources.Rss.Tests;

/// <summary>A request as the fake handler saw it.</summary>
public sealed record RecordedRequest(Uri Url, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>Answers HTTP requests from a function; never touches the network.</summary>
public sealed class FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : this((request, _) => Task.FromResult(respond(request)))
    {
    }

    public List<RecordedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers.NonValidated)
            headers[header.Key] = header.Value.ToString();
        Requests.Add(new RecordedRequest(request.RequestUri!, headers));

        var response = await respond(request, cancellationToken);
        response.RequestMessage ??= request;
        return response;
    }
}

/// <summary>Collects log entries.</summary>
public sealed class ListLogger : IPluginLogger
{
    public List<(PluginLogLevel Level, string Message)> Entries { get; } = [];

    public void Log(PluginLogLevel level, string message, Exception? exception = null) => Entries.Add((level, message));
}

/// <summary>A plugin host with a fake clock and a fake network.</summary>
public sealed class FakePluginHost : IPluginHost, IDisposable
{
    public static readonly DateTimeOffset DefaultNow = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    public FakePluginHost(FakeHttpHandler handler, FakeTimeProvider? time = null)
    {
        Handler = handler;
        HttpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        Time = time ?? new FakeTimeProvider(DefaultNow);
    }

    public FakeHttpHandler Handler { get; }

    public FakeTimeProvider Time { get; }

    public ListLogger Log { get; } = new();

    public string DataDirectory => Path.GetTempPath();

    public ISecretStore Secrets => throw new NotSupportedException();

    public IPluginLogger Logger => Log;

    public HttpClient HttpClient { get; }

    public TimeProvider TimeProvider => Time;

    public SettingsValues GetPluginSettings() => SettingsValues.Empty;

    public void Dispose() => HttpClient.Dispose();
}

/// <summary>Sample files and helpers to build responses from them.</summary>
public static class Samples
{
    static Samples() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Text(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name), Encoding.UTF8);

    public static byte[] Bytes(string name) => Encoding.UTF8.GetBytes(Text(name));

    /// <summary>A template sample with <c>{{encoding}}</c> filled in and encoded with that encoding.</summary>
    public static byte[] Encoded(string name, string encodingName, string? declaredName = null) =>
        Encoding.GetEncoding(encodingName).GetBytes(Text(name).Replace("{{encoding}}", declaredName ?? encodingName, StringComparison.Ordinal));

    public static HttpResponseMessage Ok(byte[] body, string? contentType = "application/rss+xml", params (string Name, string Value)[] headers)
    {
        var content = new ByteArrayContent(body);
        if (contentType is not null)
            content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        foreach (var (name, value) in headers)
        {
            if (!response.Headers.TryAddWithoutValidation(name, value))
                content.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    public static HttpResponseMessage Status(HttpStatusCode code) => new(code) { Content = new ByteArrayContent([]) };
}
