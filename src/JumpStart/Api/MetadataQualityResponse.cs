using System.Collections.Generic;

namespace JumpStart.Api;

/// <summary>The metadata quality report for the dashboard.</summary>
public sealed class MetadataQualityResponse
{
    /// <summary>Gets how many items were scored.</summary>
    public required int Total { get; init; }

    /// <summary>Gets how many of them have complete metadata (score 100).</summary>
    public required int Complete { get; init; }

    /// <summary>Gets the average score, or <see langword="null"/> when no item was scored.</summary>
    public double? Average { get; init; }

    /// <summary>Gets how many items have incomplete metadata.</summary>
    public required int Incomplete { get; init; }

    /// <summary>Gets how many incomplete items lack a poster, backdrop or logo that Jellyfin could fetch.</summary>
    public int MissingArtwork { get; init; }

    /// <summary>Gets the incomplete items with the lowest scores first, at most the requested number.</summary>
    public required IReadOnlyList<MetadataQualityItem> Items { get; init; }
}
