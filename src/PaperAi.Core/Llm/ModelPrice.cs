namespace PaperAi.Core.Llm;

/// <summary>Where a model price comes from.</summary>
public enum PriceSource
{
    /// <summary>Entered by the user in the model profile.</summary>
    Profile,
    /// <summary>Reported by the provider's model list.</summary>
    Provider,
    /// <summary>A local server (Ollama): no charge.</summary>
    Local,
}

/// <summary>Price of a model in US dollars per million tokens.</summary>
public sealed record ModelPrice(decimal PromptPerMillion, decimal CompletionPerMillion, PriceSource Source)
{
    /// <summary>Cost of a request.</summary>
    public decimal Cost(long promptTokens, long completionTokens) =>
        (promptTokens * PromptPerMillion + completionTokens * CompletionPerMillion) / 1_000_000m;

    /// <summary>The model costs nothing.</summary>
    public bool IsFree => PromptPerMillion == 0 && CompletionPerMillion == 0;
}

/// <summary>Tokens and money spent by a run or a period.</summary>
/// <param name="PromptTokens">Input tokens.</param>
/// <param name="CompletionTokens">Output tokens.</param>
/// <param name="CostUsd">Known cost in US dollars.</param>
/// <param name="CostComplete">The cost of every request is known; otherwise <paramref name="CostUsd"/> is a lower bound.</param>
public sealed record UsageTotals(long PromptTokens, long CompletionTokens, decimal CostUsd, bool CostComplete)
{
    /// <summary>Nothing spent.</summary>
    public static UsageTotals Zero { get; } = new(0, 0, 0, true);

    /// <summary>All tokens.</summary>
    public long Tokens => PromptTokens + CompletionTokens;
}

/// <summary>The run stopped asking the model because a spending limit was reached.</summary>
public sealed class LlmBudgetExceededException(string message) : LlmException(message);
