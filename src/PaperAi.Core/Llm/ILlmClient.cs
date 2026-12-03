namespace PaperAi.Core.Llm;

/// <summary>A chat model behind an OpenAI-compatible API.</summary>
public interface ILlmClient
{
    /// <summary>Model identifier, for logs.</summary>
    string Model { get; }

    /// <summary>Known price of the model; <c>null</c> when unknown.</summary>
    ModelPrice? Price => null;

    /// <summary>Runs one chat completion. Rate limits are handled inside; other failures throw <see cref="LlmException"/>.</summary>
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);
}

/// <summary>Lists models of a provider; used by the settings screen.</summary>
public interface ILlmModelLister
{
    /// <summary>Returns model identifiers from <c>/models</c>.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? apiKey, CancellationToken ct);
}

/// <summary>A chat request.</summary>
/// <param name="System">System prompt.</param>
/// <param name="User">User message.</param>
/// <param name="SchemaName">Name of the expected JSON schema.</param>
/// <param name="JsonSchema">JSON schema of the answer; providers that refuse schemas get JSON mode, then plain text.</param>
/// <param name="Temperature">Sampling temperature.</param>
public sealed record LlmRequest(string System, string User, string SchemaName, string JsonSchema, float Temperature = 0.2f);

/// <summary>A chat answer.</summary>
/// <param name="Content">Assistant message text.</param>
/// <param name="PromptTokens">Input tokens, if the provider reported them.</param>
/// <param name="CompletionTokens">Output tokens, if the provider reported them.</param>
/// <param name="Cost">Cost in US dollars: reported by the provider or computed from the model price; <c>null</c> when unknown.</param>
public sealed record LlmResponse(string Content, long PromptTokens, long CompletionTokens, decimal? Cost = null);

/// <summary>A model call failed. The message never contains keys or request headers.</summary>
public class LlmException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The provider keeps refusing because of rate limits; the run should stop asking for now.</summary>
public sealed class LlmRateLimitException(string message, TimeSpan? retryAfter) : LlmException(message)
{
    /// <summary>How long the provider asked to wait, if known.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
