using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;

namespace PaperAi.Core.Llm;

/// <summary>Result of checking a model profile.</summary>
/// <param name="Ok">The model answered with valid JSON.</param>
/// <param name="Message">Error text from the provider, or the model's answer.</param>
/// <param name="Elapsed">How long the request took.</param>
public sealed record ProbeResult(bool Ok, string Message, TimeSpan Elapsed);

/// <summary>The "Check" button: one tiny request with the profile as entered, before it is saved.</summary>
public sealed class ModelProbe(TimeProvider time, ILoggerFactory loggerFactory)
{
    private const string Schema = """{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"],"additionalProperties":false}""";

    public async Task<ProbeResult> CheckAsync(ModelProfile profile, string? apiKey, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out _))
                return new ProbeResult(false, "The address is not a valid URL.", TimeSpan.Zero);
            if (string.IsNullOrWhiteSpace(profile.Model))
                return new ProbeResult(false, "No model selected.", TimeSpan.Zero);

            var client = new OpenAiCompatibleClient(profile.BaseUrl, apiKey, profile.Model, new AdaptiveLimiter(1, time), time,
                loggerFactory.CreateLogger<ModelProbe>(),
                new LlmClientOptions { MaxRateLimitRetries = 0, RequestTimeout = TimeSpan.FromSeconds(90) });
            var response = await client.CompleteAsync(
                new LlmRequest("You are a health check.", "Answer with {\"ok\": true}.", "health_check", Schema), ct);
            var ok = JsonAnswer.TryParseObject(response.Content) is { } obj && JsonAnswer.GetString(obj, "ok") == "true";
            return new ProbeResult(ok, ok ? "OK" : $"Unexpected answer: {Text.TextTools.Truncate(response.Content, 200)}", stopwatch.Elapsed);
        }
        catch (LlmException e)
        {
            return new ProbeResult(false, e.Message, stopwatch.Elapsed);
        }
    }
}
