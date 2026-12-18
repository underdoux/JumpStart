using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>A library item whose metadata is incomplete.</summary>
public sealed class MetadataQualityItem
{
    /// <summary>Gets the Jellyfin item ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the item name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the item kind: <c>Movie</c>, <c>Series</c> or <c>Episode</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>Gets the production year, if known.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the series name of an episode.</summary>
    public string? SeriesName { get; init; }

    /// <summary>Gets the season number of an episode.</summary>
    public int? SeasonNumber { get; init; }

    /// <summary>Gets the episode number of an episode.</summary>
    public int? EpisodeNumber { get; init; }

    /// <summary>Gets the score, 0–100.</summary>
    public required int Score { get; init; }

    /// <summary>Gets the missing metadata, the most important first.</summary>
    public required IReadOnlyList<QualityCheck> Missing { get; init; }
}
