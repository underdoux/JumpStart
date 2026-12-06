using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Ratings;

namespace JumpStart.Aggregation;

/// <summary>
/// The settings the aggregation engine needs, decoupled from Jellyfin's configuration classes.
/// </summary>
public sealed record EnrichmentSettings
{
    /// <summary>Gets the defaults.</summary>
    public static EnrichmentSettings Default { get; } = new();

    /// <summary>Gets the minimum confidence for a title search to count as identified.</summary>
    public int MinimumConfidence { get; init; } = ConfidenceScore.HighThreshold;

    /// <summary>Gets the field priorities.</summary>
    public FieldPriorityPolicy FieldPriorities { get; init; } = FieldPriorityPolicy.Default;

    /// <summary>Gets the Unified Score settings.</summary>
    public UnifiedScoreSettings UnifiedScore { get; init; } = UnifiedScoreSettings.Default;

    /// <summary>Gets the community rating sources in order of preference.</summary>
    public IReadOnlyList<RatingChoice> CommunityRating { get; init; } = [RatingChoice.Imdb, RatingChoice.Tmdb];

    /// <summary>Gets the critic rating sources in order of preference.</summary>
    public IReadOnlyList<RatingChoice> CriticRating { get; init; } = [RatingChoice.RottenTomatoes, RatingChoice.Metacritic];

    /// <summary>Gets the maximum number of actors returned.</summary>
    public int MaxCastMembers { get; init; } = 25;
}
