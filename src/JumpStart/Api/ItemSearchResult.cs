using System;

namespace JumpStart.Api;

/// <summary>A library item found by the dashboard's ratings lookup.</summary>
public sealed class ItemSearchResult
{
    /// <summary>Gets the Jellyfin item ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the item name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the item kind: <c>Movie</c>, <c>Series</c>, <c>Season</c> or <c>Episode</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>Gets the production year, if known.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the series name of a season or episode.</summary>
    public string? SeriesName { get; init; }
}
