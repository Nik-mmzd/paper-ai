using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Settings;
using PaperAi.Plugins;

namespace PaperAi.Core.Llm;

/// <summary>Creates model clients for the configured profiles.</summary>
public interface ILlmClientFactory
{
    /// <summary>Creates a client for a profile; all clients created with the same limiter share its slots.</summary>
    Task<ILlmClient> CreateAsync(string profileName, ModelProfile profile, AdaptiveLimiter limiter, CancellationToken ct);
}

/// <summary>Creates <see cref="OpenAiCompatibleClient"/> instances with keys from the secret store.</summary>
public sealed class LlmClientFactory(ISecretStore secrets, TimeProvider time, ILoggerFactory loggerFactory) : ILlmClientFactory
{
    /// <inheritdoc />
    public async Task<ILlmClient> CreateAsync(string profileName, ModelProfile profile, AdaptiveLimiter limiter, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(profile.BaseUrl) || !Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out _))
            throw new LlmException($"The address of the '{profileName}' model profile is not set.");
        if (string.IsNullOrWhiteSpace(profile.Model))
            throw new LlmException($"The model of the '{profileName}' profile is not selected.");

        var key = await secrets.GetAsync(ModelSettings.ApiKeySecretName(profileName), ct);
        var preset = ProviderPresets.Find(profile.Provider);
        if (string.IsNullOrEmpty(key) && preset is { RequiresKey: true })
            throw new LlmException($"The API key of the '{profileName}' model profile is not set.");

        return new OpenAiCompatibleClient(profile.BaseUrl, key, profile.Model, limiter, time,
            loggerFactory.CreateLogger<OpenAiCompatibleClient>());
    }
}

/// <summary>Reads <c>/models</c> of an OpenAI-compatible provider.</summary>
public sealed class LlmModelLister(HttpClient http) : ILlmModelLister
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? apiKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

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
                throw new LlmException($"The model provider returned HTTP {(int)response.StatusCode} for the model list.");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var list = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var data)
                ? data
                : doc.RootElement;
            if (list.ValueKind != JsonValueKind.Array)
                return [];

            return list.EnumerateArray()
                .Select(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) ? id.GetString() : null)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
