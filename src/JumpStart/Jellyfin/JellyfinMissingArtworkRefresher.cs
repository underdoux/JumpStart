using System;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;

namespace JumpStart.Jellyfin;

/// <summary>
/// Queues Jellyfin image refreshes that fill missing images and replace nothing.
/// </summary>
public sealed class JellyfinMissingArtworkRefresher : IMissingArtworkRefresher
{
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyfinMissingArtworkRefresher"/> class.
    /// </summary>
    /// <param name="providerManager">Jellyfin's metadata and image providers.</param>
    /// <param name="fileSystem">Jellyfin's file system, for the refresh's directory cache.</param>
    public JellyfinMissingArtworkRefresher(IProviderManager providerManager, IFileSystem fileSystem)
    {
        _providerManager = providerManager;
        _fileSystem = fileSystem;
    }

    /// <summary>
    /// Builds refresh options that leave metadata alone and download only images the item lacks.
    /// </summary>
    /// <param name="fileSystem">Jellyfin's file system.</param>
    /// <returns>The refresh options.</returns>
    public static MetadataRefreshOptions MissingImagesOnly(IFileSystem fileSystem) => new(new DirectoryService(fileSystem))
    {
        MetadataRefreshMode = MetadataRefreshMode.None,
        ImageRefreshMode = MetadataRefreshMode.FullRefresh,
        ReplaceAllImages = false,
        ReplaceAllMetadata = false,
    };

    /// <inheritdoc />
    public void QueueMissingImages(Guid itemId)
        => _providerManager.QueueRefresh(itemId, MissingImagesOnly(_fileSystem), RefreshPriority.Low);
}
