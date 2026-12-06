using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// One provider's rating of a title, kept exactly as the provider reported it.
/// </summary>
/// <param name="Source">Whose rating this is.</param>
/// <param name="Provider">The provider that delivered it.</param>
/// <param name="Score">Raw score.</param>
/// <param name="MaxScore">Highest possible score (10 or 100).</param>
public sealed record ProviderRating(RatingSource Source, MetadataSource Provider, double Score, double MaxScore)
{
    /// <summary>Gets the number of votes; <c>null</c> for critic aggregates that report none.</summary>
    public long? Votes { get; init; }

    /// <summary>Gets a link to the rating on the source's site.</summary>
    public Uri? Url { get; init; }

    /// <summary>Gets the score on a 0–10 scale.</summary>
    public double Normalized => MaxScore > 0 ? 10 * Score / MaxScore : 0;

    /// <summary>Checks the score is a usable number inside its range.</summary>
    /// <returns><c>true</c> if the rating can be used.</returns>
    public bool IsValid() => double.IsFinite(Score) && double.IsFinite(MaxScore) && MaxScore > 0 && Score >= 0 && Score <= MaxScore && Votes is null or >= 0;
}
