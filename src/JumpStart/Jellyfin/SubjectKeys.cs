using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace JumpStart.Jellyfin;

/// <summary>
/// Finds the Jump Start subject key of a Jellyfin item.
/// </summary>
internal static class SubjectKeys
{
    /// <summary>
    /// Gets the subject key from the item's TMDB ID (or its series' TMDB ID and numbers).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The key, or <c>null</c> if the item is not a supported type or has no TMDB identity.</returns>
    public static string? ForItem(BaseItem item)
    {
        var (kind, tmdbId, season, episode) = item switch
        {
            Movie m => (MediaKind.Movie, m.GetProviderId(MetadataProvider.Tmdb), null, null),
            Series s => (MediaKind.Series, s.GetProviderId(MetadataProvider.Tmdb), null, null),
            Season s => (MediaKind.Season, s.Series?.GetProviderId(MetadataProvider.Tmdb), s.IndexNumber, null),
            Episode e => (MediaKind.Episode, e.Series?.GetProviderId(MetadataProvider.Tmdb), e.ParentIndexNumber, e.IndexNumber),
            _ => ((MediaKind?)null, (string?)null, (int?)null, (int?)null),
        };

        var id = new ExternalIds { Tmdb = tmdbId }.Tmdb;
        if (kind is not MediaKind k || id is null
            || (k is MediaKind.Season or MediaKind.Episode && season is null)
            || (k == MediaKind.Episode && episode is null))
        {
            return null;
        }

        return new MediaQuery { Kind = k, SeasonNumber = season, EpisodeNumber = episode }.SubjectKey(id);
    }
}
