using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// One search result from a provider.
/// </summary>
/// <param name="Source">Provider that returned it.</param>
/// <param name="ProviderItemId">The provider's own ID for the title.</param>
/// <param name="Title">Localized title.</param>
public sealed record MatchCandidate(MetadataSource Source, string ProviderItemId, string Title)
{
    /// <summary>Gets the original-language title.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>Gets the release or first-air year.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the release or first-air date.</summary>
    public DateOnly? PremiereDate { get; init; }

    /// <summary>Gets the plot summary.</summary>
    public string? Overview { get; init; }

    /// <summary>Gets a poster URL.</summary>
    public Uri? ImageUrl { get; init; }
}
