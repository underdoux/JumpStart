using System.Collections.Generic;
using JumpStart.Core.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace JumpStart.Jellyfin;

/// <summary>
/// Reads which metadata a Jellyfin item already has, for the metadata quality score.
/// Uses only data Jellyfin keeps on the item itself, so it needs no extra database query per item.
/// </summary>
internal static class MetadataQualityReader
{
    /// <summary>
    /// Gets the scored kind of an item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>Movie, series or episode; <see langword="null"/> for anything else.</returns>
    public static MediaKind? KindOf(BaseItem item) => item switch
    {
        Movie => MediaKind.Movie,
        Series => MediaKind.Series,
        Episode => MediaKind.Episode,
        _ => null,
    };

    /// <summary>
    /// Lists the quality checks the item passes.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The checks it passes.</returns>
    public static IReadOnlySet<QualityCheck> Read(BaseItem item)
    {
        var present = new HashSet<QualityCheck>();
        Add(present, QualityCheck.Title, !string.IsNullOrWhiteSpace(item.Name));
        Add(present, QualityCheck.Overview, !string.IsNullOrWhiteSpace(item.Overview));
        Add(present, QualityCheck.PremiereDate, item.PremiereDate is not null || item.ProductionYear is > 0);
        Add(present, QualityCheck.Genres, item.Genres is { Length: > 0 });
        Add(present, QualityCheck.PrimaryImage, item.HasImage(ImageType.Primary, 0));
        Add(present, QualityCheck.Backdrop, item.HasImage(ImageType.Backdrop, 0));
        Add(present, QualityCheck.Logo, item.HasImage(ImageType.Logo, 0));
        Add(present, QualityCheck.CommunityRating, item.CommunityRating is > 0);
        Add(present, QualityCheck.OfficialRating, !string.IsNullOrWhiteSpace(item.OfficialRating));
        Add(
            present,
            QualityCheck.ProviderId,
            HasId(item, MetadataProvider.Tmdb) || HasId(item, MetadataProvider.Imdb) || HasId(item, MetadataProvider.Tvdb));
        return present;
    }

    private static bool HasId(BaseItem item, MetadataProvider provider) => !string.IsNullOrWhiteSpace(item.GetProviderId(provider));

    private static void Add(HashSet<QualityCheck> present, QualityCheck check, bool passes)
    {
        if (passes)
        {
            present.Add(check);
        }
    }
}
