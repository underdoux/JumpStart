using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// Normalized details of one title from one provider. Provider-specific formats never leave the adapter.
/// </summary>
public sealed record ProviderRecord
{
    /// <summary>Gets the provider.</summary>
    public required MetadataSource Source { get; init; }

    /// <summary>Gets the kind of item.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets identifiers reported by the provider.</summary>
    public ExternalIds Ids { get; init; } = ExternalIds.Empty;

    /// <summary>Gets the language the text fields are in, if the provider says.</summary>
    public string? Language { get; init; }

    /// <summary>Gets the title.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the original-language title.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>
    /// Gets other titles the provider knows for the item (regional, translated or former titles). Used only to
    /// identify a file; never written to Jellyfin.
    /// </summary>
    public IReadOnlyList<string> AlternativeTitles { get; init; } = [];

    /// <summary>Gets a value indicating whether the provider files the item under animation.</summary>
    public bool IsAnimation { get; init; }

    /// <summary>Gets the original language as an ISO 639-1 code (for example <c>ja</c>), when the provider reports it.</summary>
    public string? OriginalLanguage { get; init; }

    /// <summary>Gets the plot summary.</summary>
    public string? Overview { get; init; }

    /// <summary>Gets the tagline.</summary>
    public string? Tagline { get; init; }

    /// <summary>Gets the release or first-air date.</summary>
    public DateOnly? PremiereDate { get; init; }

    /// <summary>Gets the last-air date.</summary>
    public DateOnly? EndDate { get; init; }

    /// <summary>Gets the runtime in minutes.</summary>
    public int? RuntimeMinutes { get; init; }

    /// <summary>Gets genres.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>Gets studios or networks.</summary>
    public IReadOnlyList<string> Studios { get; init; } = [];

    /// <summary>Gets production countries.</summary>
    public IReadOnlyList<string> ProductionLocations { get; init; } = [];

    /// <summary>Gets keywords.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Gets the certification in the requested country.</summary>
    public string? OfficialRating { get; init; }

    /// <summary>Gets the official website.</summary>
    public Uri? HomePage { get; init; }

    /// <summary>Gets whether the series is still airing.</summary>
    public SeriesState SeriesStatus { get; init; }

    /// <summary>Gets the movie collection name.</summary>
    public string? CollectionName { get; init; }

    /// <summary>Gets the provider's ID of the movie collection.</summary>
    public string? CollectionId { get; init; }

    /// <summary>Gets cast and crew in billing order.</summary>
    public IReadOnlyList<PersonCredit> People { get; init; } = [];

    /// <summary>Gets image candidates.</summary>
    public IReadOnlyList<ArtworkCandidate> Artwork { get; init; } = [];

    /// <summary>Gets ratings reported with the details.</summary>
    public IReadOnlyList<ProviderRating> Ratings { get; init; } = [];

    /// <summary>Gets the release or first-air year.</summary>
    public int? Year => PremiereDate?.Year;
}
