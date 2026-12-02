namespace Smartstore.Core.AI;

/// <summary>
/// Provider-reported token counts. Input includes cached tokens; output includes reasoning tokens.
/// Total preserves the provider's total, which may include additional token categories.
/// </summary>
public record AITokenUsage(long InputTokens, long OutputTokens, long TotalTokens)
{
    /// <summary>
    /// Returns the sum of the two usage snapshots.
    /// </summary>
    public AITokenUsage Add(AITokenUsage other)
        => new(InputTokens + other.InputTokens, OutputTokens + other.OutputTokens, TotalTokens + other.TotalTokens);

    /// <summary>
    /// Returns the difference from an earlier usage snapshot.
    /// </summary>
    public AITokenUsage Subtract(AITokenUsage before)
        => new(InputTokens - before.InputTokens, OutputTokens - before.OutputTokens, TotalTokens - before.TotalTokens);
}
