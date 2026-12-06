using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Ratings;

/// <summary>
/// Tuning of the Unified Score. Defaults are documented tuning choices, not published statistics.
/// </summary>
public sealed record UnifiedScoreSettings
{
    /// <summary>Gets the default settings from docs/PROVIDER_ANALYSIS.md §5.</summary>
    public static UnifiedScoreSettings Default { get; } = new();

    /// <summary>Gets the weight per rating source; sources not listed weigh 0.</summary>
    public IReadOnlyDictionary<RatingSource, double> Weights { get; init; } = new Dictionary<RatingSource, double>
    {
        [RatingSource.Imdb] = 0.40,
        [RatingSource.Tmdb] = 0.35,
        [RatingSource.Trakt] = 0.25,
    };

    /// <summary>Gets the vote count at which a source's own score and the prior weigh equally.</summary>
    public IReadOnlyDictionary<RatingSource, long> MinimumVotes { get; init; } = new Dictionary<RatingSource, long>
    {
        [RatingSource.Imdb] = 1000,
        [RatingSource.Tmdb] = 100,
        [RatingSource.Trakt] = 100,
    };

    /// <summary>Gets the prior mean on the 0–10 scale that low-vote ratings are pulled toward.</summary>
    public double PriorMean { get; init; } = 6.5;

    /// <summary>Gets the share of the total weight that must be present for a score to be reported.</summary>
    public double MinimumWeightShare { get; init; } = 0.5;
}
