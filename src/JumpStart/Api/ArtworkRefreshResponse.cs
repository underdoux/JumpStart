namespace JumpStart.Api;

/// <summary>The result of asking Jellyfin for missing images.</summary>
public sealed class ArtworkRefreshResponse
{
    /// <summary>Gets how many items were queued for an image refresh.</summary>
    public required int Queued { get; init; }

    /// <summary>Gets how many items that lack images were left for a later request.</summary>
    public required int Remaining { get; init; }
}
