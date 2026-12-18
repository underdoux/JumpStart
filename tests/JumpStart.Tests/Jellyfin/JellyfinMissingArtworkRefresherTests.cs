using System;
using System.Collections.Generic;
using System.Reflection;
using JumpStart.Jellyfin;
using JumpStart.Tests.FileOperations;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Xunit;

namespace JumpStart.Tests.Jellyfin;

public sealed class JellyfinMissingArtworkRefresherTests
{
    [Fact]
    public void QueueMissingImages_AsksForImagesOnly_AndReplacesNothing()
    {
        var calls = new List<object?[]>();
        var providers = DispatchProxy.Create<IProviderManager, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        ((JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy)(object)providers).Handler = (method, args) =>
        {
            if (method.Name == nameof(IProviderManager.QueueRefresh))
            {
                calls.Add(args);
            }

            return null;
        };
        var fileSystem = DispatchProxy.Create<IFileSystem, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        var itemId = Guid.NewGuid();

        new JellyfinMissingArtworkRefresher(providers, fileSystem).QueueMissingImages(itemId);

        var call = Assert.Single(calls);
        Assert.Equal(itemId, call[0]);
        var options = Assert.IsType<MetadataRefreshOptions>(call[1]);
        Assert.Equal(MetadataRefreshMode.None, options.MetadataRefreshMode);
        Assert.Equal(MetadataRefreshMode.FullRefresh, options.ImageRefreshMode);
        Assert.False(options.ReplaceAllImages);
        Assert.False(options.ReplaceAllMetadata);
        Assert.Empty(options.ReplaceImages);
        Assert.False(options.IsReplacingImage(ImageType.Primary));
        Assert.False(options.IsReplacingImage(ImageType.Backdrop));
        Assert.False(options.IsReplacingImage(ImageType.Logo));
        Assert.Equal(RefreshPriority.Low, call[2]);
    }
}
