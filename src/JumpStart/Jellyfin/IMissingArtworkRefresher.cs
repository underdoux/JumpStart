using System;

namespace JumpStart.Jellyfin;

/// <summary>
/// Asks Jellyfin to download the images an item is missing.
/// </summary>
public interface IMissingArtworkRefresher
{
    /// <summary>
    /// Queues a refresh that fills only the missing images of one item.
    /// Metadata and existing images stay as they are, and no media file moves.
    /// </summary>
    /// <param name="itemId">The Jellyfin item.</param>
    void QueueMissingImages(Guid itemId);
}
