using System.Globalization;
using PaperAi.Core.Pipeline;

namespace PaperAi.Core.Llm;

/// <summary>
/// Refuses further model requests once the run has spent its allowance. Requests already in flight finish,
/// so the limit can be exceeded by their cost. Unknown costs (no price) are not counted.
/// </summary>
public sealed class BudgetedLlmClient(ILlmClient inner, UsageMeter usage, decimal allowanceUsd, string limitDescription) : ILlmClient
{
    /// <inheritdoc />
    public string Model => inner.Model;

    /// <inheritdoc />
    public ModelPrice? Price => inner.Price;

    /// <inheritdoc />
    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        // Free and unpriced models are not limited: the first costs nothing, the second cannot be counted.
        if (inner.Price is { IsFree: false } && usage.CostUsd >= allowanceUsd)
        {
            usage.BudgetExceeded = true;
            throw new LlmBudgetExceededException(string.Create(CultureInfo.InvariantCulture,
                $"Spending limit reached ({limitDescription}); the run spent ${usage.CostUsd:0.####}."));
        }

        return inner.CompleteAsync(request, ct);
    }
}
