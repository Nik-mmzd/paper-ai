using System.ClientModel;
using System.ClientModel.Primitives;
using System.Globalization;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;

namespace PaperAi.Core.Llm;

/// <summary>Options of <see cref="OpenAiCompatibleClient"/>.</summary>
public sealed record LlmClientOptions
{
    /// <summary>How many times a rate-limited request is retried.</summary>
    public int MaxRateLimitRetries { get; init; } = 4;

    /// <summary>The longest single wait for a rate limit; a longer requested wait fails the request at once.</summary>
    public TimeSpan MaxRateLimitWait { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Wait used when the provider gives no hint.</summary>
    public TimeSpan DefaultRateLimitWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Timeout of one HTTP request.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(4);
}

/// <summary>
/// Chat model over an OpenAI-compatible API (OpenRouter, Ollama, OpenCode, Anthropic...). Asks for a JSON schema
/// first; if the provider refuses, falls back to JSON mode and then to plain text, and remembers what worked.
/// Never logs the key or request headers.
/// </summary>
public sealed class OpenAiCompatibleClient : ILlmClient
{
    private readonly ChatClient _chat;
    private readonly AdaptiveLimiter _limiter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LlmClientOptions _options;
    private volatile int _formatMode; // 0 = schema, 1 = JSON mode, 2 = none
    private volatile bool _omitTemperature;

    public OpenAiCompatibleClient(
        string baseUrl,
        string? apiKey,
        string model,
        AdaptiveLimiter limiter,
        TimeProvider time,
        ILogger logger,
        LlmClientOptions? options = null,
        HttpClient? transport = null)
    {
        Model = model;
        _limiter = limiter;
        _time = time;
        _logger = logger;
        _options = options ?? new LlmClientOptions();
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(baseUrl.TrimEnd('/') + "/"),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = _options.RequestTimeout,
            UserAgentApplicationId = "PaperAi",
            Transport = transport is null ? null : new HttpClientPipelineTransport(transport),
        };
        // Providers without authentication (local Ollama) still need a non-empty credential.
        _chat = new ChatClient(model, new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey), clientOptions);
    }

    /// <inheritdoc />
    public string Model { get; }

    /// <inheritdoc />
    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        var rateLimitRetries = 0;
        var timeoutRetries = 0;
        while (true)
        {
            var mode = _formatMode;
            try
            {
                using (await _limiter.AcquireAsync(ct))
                    return await SendAsync(request, mode, ct);
            }
            catch (ClientResultException e) when (e.Status == 429)
            {
                var wait = GetRetryAfter(e) ?? TimeSpan.FromTicks(_options.DefaultRateLimitWait.Ticks * (1L << Math.Min(rateLimitRetries, 4)));
                if (_limiter.Reduce())
                    _logger.LogWarning("Rate limited by the provider; parallel requests lowered to {Limit}", _limiter.Limit);

                if (rateLimitRetries >= _options.MaxRateLimitRetries || wait > _options.MaxRateLimitWait)
                {
                    // Keep queued requests from trying before the run notices and stops.
                    _limiter.PauseFor(wait < _options.MaxRateLimitWait ? wait : _options.MaxRateLimitWait);
                    throw new LlmRateLimitException(Describe(e), wait);
                }

                rateLimitRetries++;
                _logger.LogInformation("Rate limited; all requests wait {Seconds:F0} s, then retry {Retry}", wait.TotalSeconds, rateLimitRetries);
                _limiter.PauseFor(wait);
            }
            catch (ClientResultException e) when (e.Status == 400 && !_omitTemperature && MentionsTemperature(e))
            {
                // Some models accept only their default temperature (Anthropic: Claude 4.7 and later).
                _omitTemperature = true;
                _logger.LogInformation("Provider rejected the temperature for {Model}; sending requests without it", Model);
            }
            catch (ClientResultException e) when (e.Status is 400 or 404 or 415 or 422 && mode < 2)
            {
                // Most likely the provider does not support this response format; step down and remember it.
                Interlocked.CompareExchange(ref _formatMode, mode + 1, mode);
                _logger.LogInformation(
                    "Provider rejected response format {Mode} for {Model} ({Status}); falling back",
                    FormatName(mode), Model, e.Status);
            }
            catch (ClientResultException e)
            {
                throw new LlmException(Describe(e), e);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // A local server (Ollama) answers one request at a time; queued requests time out. Lower the
                // parallelism and try again; give up when already at one request and the retry timed out too.
                if (_limiter.Reduce())
                {
                    _logger.LogWarning("The model did not answer in time; parallel requests lowered to {Limit}", _limiter.Limit);
                    continue;
                }

                if (timeoutRetries++ == 0)
                {
                    _logger.LogWarning("The model did not answer in time; retrying once");
                    continue;
                }

                throw new LlmException($"The model did not answer within {_options.RequestTimeout.TotalSeconds:F0} s.");
            }
            catch (HttpRequestException e)
            {
                throw new LlmException($"Cannot reach the model provider: {e.Message}", e);
            }
            catch (Exception e) when (e is not (LlmException or OperationCanceledException))
            {
                // The SDK is strict about OpenAI's own answer shape; other providers sometimes deviate.
                throw new LlmException($"Could not read the provider's answer: {e.GetType().Name}: {e.Message}", e);
            }
        }
    }

    private async Task<LlmResponse> SendAsync(LlmRequest request, int mode, CancellationToken ct)
    {
        var options = new ChatCompletionOptions();
        if (!_omitTemperature)
            options.Temperature = request.Temperature;
        options.ResponseFormat = mode switch
        {
            0 => ChatResponseFormat.CreateJsonSchemaFormat(request.SchemaName, BinaryData.FromString(request.JsonSchema), jsonSchemaIsStrict: true),
            1 => ChatResponseFormat.CreateJsonObjectFormat(),
            _ => null,
        };

        var system = mode == 2
            ? request.System + "\n\nAnswer with the JSON object only, without any other text."
            : request.System;
        List<ChatMessage> messages = [new SystemChatMessage(system), new UserChatMessage(request.User)];

        ClientResult<ChatCompletion> result = await _chat.CompleteChatAsync(messages, options, ct);
        var completion = result.Value;
        var text = completion.Content is { Count: > 0 }
            ? string.Concat(completion.Content.Where(p => p.Kind == ChatMessageContentPartKind.Text).Select(p => p.Text))
            : "";
        if (string.IsNullOrWhiteSpace(text))
        {
            var reason = completion.FinishReason.ToString();
            throw new LlmException($"The model returned an empty answer (finish reason: {reason}).");
        }

        return new LlmResponse(text, completion.Usage?.InputTokenCount ?? 0, completion.Usage?.OutputTokenCount ?? 0);
    }

    private TimeSpan? GetRetryAfter(ClientResultException e)
    {
        var response = e.GetRawResponse();
        if (response is null)
            return null;

        if (response.Headers.TryGetValue("retry-after-ms", out var ms)
            && double.TryParse(ms, NumberStyles.Float, CultureInfo.InvariantCulture, out var msValue))
            return TimeSpan.FromMilliseconds(msValue);

        if (response.Headers.TryGetValue("Retry-After", out var retryAfter) && !string.IsNullOrWhiteSpace(retryAfter))
        {
            if (double.TryParse(retryAfter, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                return TimeSpan.FromSeconds(Math.Max(0, seconds));
            if (DateTimeOffset.TryParse(retryAfter, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
                return Max0(at - _time.GetUtcNow());
        }

        // OpenRouter: reset time in Unix milliseconds.
        if (response.Headers.TryGetValue("X-RateLimit-Reset", out var reset)
            && long.TryParse(reset, NumberStyles.Integer, CultureInfo.InvariantCulture, out var resetMs)
            && resetMs > 1_000_000_000_000)
            return Max0(DateTimeOffset.FromUnixTimeMilliseconds(resetMs) - _time.GetUtcNow());

        return null;
    }

    private static bool MentionsTemperature(ClientResultException e)
    {
        try
        {
            return e.GetRawResponse()?.Content?.ToString().Contains("temperature", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    /// <summary>Status and the provider's error text; the SDK message does not include request headers.</summary>
    private static string Describe(ClientResultException e)
    {
        string? body = null;
        try
        {
            body = e.GetRawResponse()?.Content?.ToString();
        }
        catch (InvalidOperationException)
        {
        }

        if (string.IsNullOrWhiteSpace(body))
            return $"The model provider returned HTTP {e.Status}.";
        if (body.Length > 600)
            body = body[..600] + "…";
        return $"The model provider returned HTTP {e.Status}: {body}";
    }

    private static string FormatName(int mode) => mode switch { 0 => "json_schema", 1 => "json_object", _ => "text" };
}
