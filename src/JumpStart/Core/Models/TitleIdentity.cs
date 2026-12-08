using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// The best provider match for a movie, series or episode, with its confidence. For an episode,
/// <see cref="Title"/> is the episode title.
/// </summary>
public sealed record TitleIdentity
{
    /// <summary>Gets the kind.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets the provider that identified the title.</summary>
    public required MetadataSource Source { get; init; }

    /// <summary>Gets the provider's ID (for an episode, the series ID).</summary>
    public required string ProviderItemId { get; init; }

    /// <summary>Gets the title in the metadata language.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the original-language title.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>Gets the release or first-air year.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the confidence.</summary>
    public required ConfidenceScore Confidence { get; init; }

    /// <summary>Gets a value indicating whether the match came from a provider ID rather than a search.</summary>
    public bool IdentifiedById { get; init; }

    /// <summary>Gets the ranked search candidates (empty when identified by ID).</summary>
    public IReadOnlyList<ScoredCandidate> Candidates { get; init; } = [];
}
