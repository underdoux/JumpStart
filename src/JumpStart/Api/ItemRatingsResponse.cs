using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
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

    /// <summary>
    /// Gets the fields that Jellyfin keeps locked on this item. A provider value recorded in
    /// <see cref="Provenance"/> for one of these fields was not applied; the item keeps its own value.
    /// </summary>
    public required IReadOnlyList<MetadataFieldKey> LockedFields { get; init; }

    /// <summary>Gets a value indicating whether the whole item is locked in Jellyfin, so a refresh changes none of its fields.</summary>
    public required bool ItemLocked { get; init; }

    /// <summary>Gets when the data was stored.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
