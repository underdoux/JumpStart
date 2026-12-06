using System.Collections.Generic;

namespace JumpStart.Ratings;

/// <summary>
/// A Unified Score with every input, so it can be reproduced by hand.
/// </summary>
/// <param name="Value">The score on a 0–10 scale; <c>null</c> when there is not enough data.</param>
/// <param name="Inputs">The inputs that were used.</param>
/// <param name="AvailableWeightShare">The share of the configured weight that had a rating.</param>
public sealed record UnifiedScoreResult(double? Value, IReadOnlyList<UnifiedScoreInput> Inputs, double AvailableWeightShare)
{
    /// <summary>Gets a value indicating whether too few weighted ratings were available.</summary>
    public bool InsufficientData => Value is null;
}
