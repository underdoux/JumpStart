using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// One image offered by a provider.
/// </summary>
/// <param name="Source">Provider.</param>
/// <param name="Kind">Image kind.</param>
/// <param name="Url">Full-size image URL.</param>
public sealed record ArtworkCandidate(MetadataSource Source, ArtworkKind Kind, Uri Url)
{
    /// <summary>Gets the width in pixels.</summary>
    public int? Width { get; init; }

    /// <summary>Gets the height in pixels.</summary>
    public int? Height { get; init; }

    /// <summary>Gets the ISO 639-1 language of text in the image; <c>null</c> for no text.</summary>
    public string? Language { get; init; }

    /// <summary>Gets the provider's community rating of the image.</summary>
    public double? VoteAverage { get; init; }

    /// <summary>Gets the number of votes behind <see cref="VoteAverage"/>.</summary>
    public int? VoteCount { get; init; }
}
