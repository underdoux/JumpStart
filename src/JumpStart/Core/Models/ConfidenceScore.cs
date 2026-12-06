using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// A 0–100 identification confidence score and its band.
/// </summary>
public readonly record struct ConfidenceScore
{
    /// <summary>Lowest score in the <see cref="ConfidenceLevel.Exact"/> band.</summary>
    public const int ExactThreshold = 95;

    /// <summary>Lowest score in the <see cref="ConfidenceLevel.High"/> band.</summary>
    public const int HighThreshold = 80;

    /// <summary>Lowest score in the <see cref="ConfidenceLevel.Medium"/> band.</summary>
    public const int MediumThreshold = 60;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfidenceScore"/> struct.
    /// Values outside 0–100 are clamped.
    /// </summary>
    /// <param name="value">The raw score.</param>
    public ConfidenceScore(int value)
    {
        Value = Math.Clamp(value, 0, 100);
    }

    /// <summary>Gets the score, 0–100.</summary>
    public int Value { get; }

    /// <summary>Gets the band the score falls in.</summary>
    public ConfidenceLevel Level => Value switch
    {
        >= ExactThreshold => ConfidenceLevel.Exact,
        >= HighThreshold => ConfidenceLevel.High,
        >= MediumThreshold => ConfidenceLevel.Medium,
        _ => ConfidenceLevel.ManualReviewRequired,
    };

    /// <summary>
    /// Returns whether this score allows an automatic action under the given threshold.
    /// Scores in the manual-review band never qualify, whatever the threshold.
    /// </summary>
    /// <param name="minimumConfidence">The configured minimum confidence.</param>
    /// <returns><c>true</c> if automatic execution is allowed.</returns>
    public bool AllowsAutomaticAction(int minimumConfidence)
        => Level != ConfidenceLevel.ManualReviewRequired && Value >= minimumConfidence;
}
