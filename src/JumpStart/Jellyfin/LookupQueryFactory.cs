using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace JumpStart.Jellyfin;

/// <summary>
/// Converts Jellyfin lookup info into a <see cref="MediaQuery"/>.
/// </summary>
internal static class LookupQueryFactory
{
    public static MediaQuery Create(ItemLookupInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        var (language, country) = Language(info.MetadataLanguage, info.MetadataCountryCode);
        var query = new MediaQuery
        {
            Kind = info switch
            {
                MovieInfo => MediaKind.Movie,
                SeriesInfo => MediaKind.Series,
                SeasonInfo => MediaKind.Season,
                EpisodeInfo => MediaKind.Episode,
                _ => throw new ArgumentException("Unsupported lookup type " + info.GetType().Name, nameof(info)),
            },
            Title = info.Name,
            Year = info.Year,
            Path = string.IsNullOrEmpty(info.Path) ? null : info.Path,
            Ids = Ids(info),
            Language = language,
            Country = country,

            // Jellyfin marks only a refresh started from the dashboard as not automated.
            RefreshCache = !info.IsAutomated,
        };

        return info switch
        {
            SeasonInfo season => query with { SeriesIds = Ids(season.SeriesProviderIds), SeasonNumber = info.IndexNumber },
            EpisodeInfo episode => query with
            {
                SeriesIds = Ids(episode.SeriesProviderIds),
                SeasonNumber = info.ParentIndexNumber,
                EpisodeNumber = info.IndexNumber,
            },
            _ => query,
        };
    }

    private static ExternalIds Ids(IHasProviderIds item) => new()
    {
        Imdb = item.GetProviderId(MetadataProvider.Imdb),
        Tmdb = item.GetProviderId(MetadataProvider.Tmdb),
        Tvdb = item.GetProviderId(MetadataProvider.Tvdb),
    };

    private static ExternalIds Ids(Dictionary<string, string>? ids)
    {
        if (ids is null)
        {
            return ExternalIds.Empty;
        }

        return new ExternalIds
        {
            Imdb = ids.GetValueOrDefault(nameof(MetadataProvider.Imdb)),
            Tmdb = ids.GetValueOrDefault(nameof(MetadataProvider.Tmdb)),
            Tvdb = ids.GetValueOrDefault(nameof(MetadataProvider.Tvdb)),
        };
    }

    private static (string Language, string? Country) Language(string? language, string? country)
    {
        // Jellyfin uses "en" or regional tags such as "pt-BR"; the region wins over the library country.
        var parts = (string.IsNullOrWhiteSpace(language) ? "en" : language.Trim()).Split('-', 2);
        var region = parts.Length == 2 ? parts[1] : country;
        return (parts[0], string.IsNullOrWhiteSpace(region) ? null : region.Trim().ToUpperInvariant());
    }
}
