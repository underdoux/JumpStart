using System.Collections.Generic;
using JumpStart.Core.Models;
using JumpStart.Ratings;

namespace JumpStart.Aggregation;

/// <summary>
/// Everything Jump Start found for one item.
/// </summary>
public sealed record EnrichmentResult
{
    /// <summary>Gets the subject key, for example <c>movie:tmdb:603</c>.</summary>
    public required string SubjectKey { get; init; }

    /// <summary>Gets the identification confidence.</summary>
    public required ConfidenceScore Confidence { get; init; }

    /// <summary>Gets a value indicating whether the identity came from an external ID rather than a title search.</summary>
    public required bool IdentifiedById { get; init; }

    /// <summary>
    /// Gets the season and episode found from the air date, when an episode named by date was looked up.
    /// <c>null</c> otherwise.
    /// </summary>
    public EpisodeAddress? EpisodeFoundByDate { get; init; }

    /// <summary>Gets the merged metadata and its provenance.</summary>
    public required MergedMetadata Metadata { get; init; }

    /// <summary>Gets every rating collected, at most one per rating source.</summary>
    public required IReadOnlyList<ProviderRating> Ratings { get; init; }

    /// <summary>Gets the Unified Score.</summary>
    public required UnifiedScoreResult UnifiedScore { get; init; }

    /// <summary>Gets the value for Jellyfin's community rating (0–10), or <c>null</c> to leave it alone.</summary>
    public float? CommunityRating { get; init; }

    /// <summary>Gets the value for Jellyfin's critic rating (0–100), or <c>null</c> to leave it alone.</summary>
    public float? CriticRating { get; init; }
}
