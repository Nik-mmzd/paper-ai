using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;
using PaperAi.Plugins;

namespace PaperAi.Core.Llm;

/// <summary>Creates model clients for the configured presets.</summary>
public interface ILlmClientFactory
{
    /// <summary>Creates a client for a preset; all clients created with the same limiter share its slots.</summary>
    Task<ILlmClient> CreateAsync(ModelPreset preset, AdaptiveLimiter limiter, CancellationToken ct);
}

/// <summary>Creates <see cref="OpenAiCompatibleClient"/> instances with keys from the secret store and known prices.</summary>
public sealed class LlmClientFactory(ISecretStore secrets, ModelPricing pricing, TimeProvider time, ILoggerFactory loggerFactory)
    : ILlmClientFactory
{
    /// <inheritdoc />
    public async Task<ILlmClient> CreateAsync(ModelPreset preset, AdaptiveLimiter limiter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var profile = preset;
        if (preset.Id.Length == 0)
            throw new LlmException("No model is set up.");
        if (string.IsNullOrWhiteSpace(profile.BaseUrl) || !Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out _))
            throw new LlmException($"The address of the model '{preset.Name}' is not set.");
        if (string.IsNullOrWhiteSpace(profile.Model))
            throw new LlmException($"The model of '{preset.Name}' is not selected.");

        var key = await secrets.GetAsync(ModelSettings.ApiKeySecretName(preset.Id), ct);
        var provider = ProviderPresets.Find(profile.Provider);
        if (string.IsNullOrEmpty(key) && provider is { RequiresKey: true })
            throw new LlmException($"The API key of the model '{preset.Name}' is not set.");

        var price = await pricing.ResolveAsync(profile, key, ct);
        if (price is null)
            loggerFactory.CreateLogger<LlmClientFactory>().LogInformation(
                "Price of {Model} is unknown; its cost is not counted", profile.Model);

        return new OpenAiCompatibleClient(profile.BaseUrl, key, profile.Model, limiter, time,
            loggerFactory.CreateLogger<OpenAiCompatibleClient>(), price: price);
    }
}

/// <summary>A model of a provider's list.</summary>
/// <param name="Id">Model identifier.</param>
/// <param name="Price">Price if the provider publishes it.</param>
public sealed record ModelInfo(string Id, ModelPrice? Price);

/// <summary>Reads <c>/models</c> of an OpenAI-compatible provider.</summary>
public sealed class LlmModelLister(HttpClient http) : ILlmModelLister
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? apiKey, CancellationToken ct) =>
        (await ListModelDetailsAsync(baseUrl, apiKey, ct)).Select(m => m.Id).ToList();

    /// <summary>Model identifiers with prices, where the provider publishes them (OpenRouter, OpenCode).</summary>
    public async Task<IReadOnlyList<ModelInfo>> ListModelDetailsAsync(string baseUrl, string? apiKey, CancellationToken ct)
    {
        // Anthropic serves /models from its native API rather than the OpenAI compatibility layer: it takes a
        // version header and pages 20 models by default (up to 1000).
        var anthropic = IsAnthropic(baseUrl);
        var url = baseUrl.TrimEnd('/') + "/models" + (anthropic ? "?limit=1000" : "");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        if (anthropic)
            request.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token);
        }
        catch (HttpRequestException e)
        {
            throw new LlmException($"Cannot reach the model provider: {e.Message}", e);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LlmException("The model provider did not answer within 30 s.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // The provider's own explanation; the request (key, headers) is never part of the message.
                var body = await response.Content.ReadAsStringAsync(ct);
                if (body.Length > 600)
                    body = body[..600] + "…";
                var status = (int)response.StatusCode;
                throw new LlmException(string.IsNullOrWhiteSpace(body)
                    ? $"The model provider returned HTTP {status} for the model list."
                    : $"The model provider returned HTTP {status} for the model list: {body.Trim()}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return ParseModels(doc.RootElement);
        }
    }

    /// <summary>Value of the <c>anthropic-version</c> header for Anthropic's model list.</summary>
    internal const string AnthropicVersion = "2023-06-01";

    private static bool IsAnthropic(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
        && string.Equals(uri.Host, "api.anthropic.com", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<ModelInfo> ParseModels(JsonElement root)
    {
        var list = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) ? data : root;
        if (list.ValueKind != JsonValueKind.Array)
            return [];

        return list.EnumerateArray()
            .Where(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            .Select(m => new ModelInfo(m.GetProperty("id").GetString()!, ParsePrice(m)))
            .Where(m => !string.IsNullOrWhiteSpace(m.Id))
            .DistinctBy(m => m.Id, StringComparer.Ordinal)
            .OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// OpenRouter: <c>pricing.prompt</c>/<c>pricing.completion</c> in dollars per token (strings).
    /// OpenCode: <c>cost.text.input.price</c>/<c>cost.text.output.price</c> in dollars per million tokens.
    /// </summary>
    internal static ModelPrice? ParsePrice(JsonElement model)
    {
        if (model.TryGetProperty("pricing", out var pricing) && pricing.ValueKind == JsonValueKind.Object
            && Number(pricing, "prompt") is { } prompt && Number(pricing, "completion") is { } completion
            && prompt >= 0 && completion >= 0)
            return new ModelPrice(prompt * 1_000_000m, completion * 1_000_000m, PriceSource.Provider);

        if (model.TryGetProperty("cost", out var cost) && cost.ValueKind == JsonValueKind.Object
            && cost.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.Object
            && text.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object
            && text.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Object
            && Number(input, "price") is { } inPrice && Number(output, "price") is { } outPrice
            && inPrice >= 0 && outPrice >= 0)
            return new ModelPrice(inPrice, outPrice, PriceSource.Provider);

        return null;
    }

    private static decimal? Number(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var d) => d,
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) => s,
            _ => null,
        };
    }
}

/// <summary>
/// Finds the price of a model: entered in the profile, free for local servers, or from the provider's model list
/// (cached for the session). Unknown prices stay unknown: their cost is not counted.
/// </summary>
public sealed class ModelPricing(LlmModelLister lister, TimeProvider time, ILogger<ModelPricing> logger)
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(1);

    // The whole model list per address: looking up another model of the same provider needs no request.
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyDictionary<string, ModelPrice?> Prices)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public async Task<ModelPrice?> ResolveAsync(ModelProfile profile, string? apiKey, CancellationToken ct)
    {
        if (profile.PromptPricePerMillion is not null || profile.CompletionPricePerMillion is not null)
            return new ModelPrice(profile.PromptPricePerMillion ?? 0, profile.CompletionPricePerMillion ?? 0, PriceSource.Profile);

        if (IsLocal(profile))
            return new ModelPrice(0, 0, PriceSource.Local);

        var key = profile.BaseUrl.TrimEnd('/');
        if (_cache.TryGetValue(key, out var cached) && time.GetUtcNow() - cached.At < CacheLifetime)
            return cached.Prices.GetValueOrDefault(profile.Model);

        IReadOnlyDictionary<string, ModelPrice?> prices;
        try
        {
            var models = await lister.ListModelDetailsAsync(profile.BaseUrl, apiKey, ct);
            prices = models.ToDictionary(m => m.Id, m => m.Price, StringComparer.Ordinal);
        }
        catch (LlmException e)
        {
            logger.LogInformation("Could not read model prices from {BaseUrl}: {Error}", profile.BaseUrl, e.Message);
            return null; // not cached: try again next time
        }

        _cache[key] = (time.GetUtcNow(), prices);
        return prices.GetValueOrDefault(profile.Model);
    }

    /// <summary>Local servers (Ollama, a model on this computer) cost nothing.</summary>
    public static bool IsLocal(ModelProfile profile)
    {
        if (string.Equals(profile.Provider, "ollama", StringComparison.OrdinalIgnoreCase))
            return true;
        return Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback;
    }
}
