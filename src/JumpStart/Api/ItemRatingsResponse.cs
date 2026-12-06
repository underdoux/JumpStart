using System;
using System.Collections.Generic;
using JumpStart.Core.Models;
using JumpStart.Ratings;

namespace JumpStart.Api;

/// <summary>
/// Stored ratings, Unified Score and field provenance of one item.
/// </summary>
public sealed class ItemRatingsResponse
{
    /// <summary>Gets the subject key.</summary>
    public required string SubjectKey { get; init; }

    /// <summary>Gets every stored rating.</summary>
    public required IReadOnlyList<ProviderRating> Ratings { get; init; }

    /// <summary>Gets the Unified Score with the current settings, and its inputs.</summary>
    public required UnifiedScoreResult UnifiedScore { get; init; }

    /// <summary>Gets the provider of each merged field.</summary>
    public required IReadOnlyList<FieldProvenance> Provenance { get; init; }

    /// <summary>Gets when the data was stored.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
