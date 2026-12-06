using System;
using Jellyfin.Data.Enums;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace JumpStart.Jellyfin;

/// <summary>
/// Copies an <see cref="EnrichmentResult"/> into Jellyfin's item and people types.
/// Only fields with a value are set, so Jellyfin keeps data from other providers for the rest.
/// </summary>
internal static class JellyfinMapper
{
    public static MetadataResult<T> ToResult<T>(EnrichmentResult result, MediaQuery query, string providerName)
        where T : BaseItem, new()
    {
        var values = result.Metadata.Values;
        var item = new T();

        item.Name = values.Title;
        item.OriginalTitle = values.OriginalTitle;
        item.Overview = values.Overview;
        item.Tagline = values.Tagline;
        item.OfficialRating = values.OfficialRating;
        item.HomePageUrl = values.HomePage?.AbsoluteUri;
        item.CommunityRating = result.CommunityRating;
        item.CriticRating = result.CriticRating;

        if (values.PremiereDate is DateOnly premiere)
        {
            item.PremiereDate = premiere.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            item.ProductionYear = premiere.Year;
        }

        if (values.EndDate is DateOnly end)
        {
            item.EndDate = end.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }

        if (values.RuntimeMinutes is int minutes)
        {
            item.RunTimeTicks = TimeSpan.FromMinutes(minutes).Ticks;
        }

        if (values.Genres.Count > 0)
        {
            item.Genres = [.. values.Genres];
        }

        if (values.Studios.Count > 0)
        {
            item.SetStudios(values.Studios);
        }

        if (values.ProductionLocations.Count > 0)
        {
            item.ProductionLocations = [.. values.ProductionLocations];
        }

        if (values.Tags.Count > 0)
        {
            item.Tags = [.. values.Tags];
        }

        SetIds(item, values.Ids, query.Kind);

        switch (item)
        {
            case Movie movie when values.CollectionName is not null:
                movie.CollectionName = values.CollectionName;
                if (values.CollectionId is not null)
                {
                    movie.SetProviderId(MetadataProvider.TmdbCollection, values.CollectionId);
                }

                break;
            case Series series when values.SeriesStatus != SeriesState.Unknown:
                series.Status = values.SeriesStatus switch
                {
                    SeriesState.Continuing => SeriesStatus.Continuing,
                    SeriesState.Ended => SeriesStatus.Ended,
                    _ => SeriesStatus.Unreleased,
                };
                break;
            case Season:
                item.IndexNumber = query.SeasonNumber;
                break;
            case Episode:
                item.IndexNumber = query.EpisodeNumber;
                item.ParentIndexNumber = query.SeasonNumber;
                break;
        }

        var metadata = new MetadataResult<T>
        {
            Item = item,
            HasMetadata = true,
            Provider = providerName,
            ResultLanguage = query.Language,
            QueriedById = result.IdentifiedById,
        };

        foreach (var person in values.People)
        {
            metadata.AddPerson(ToPerson(person));
        }

        return metadata;
    }

    public static PersonInfo ToPerson(PersonCredit credit)
    {
        ArgumentNullException.ThrowIfNull(credit);

        var person = new PersonInfo
        {
            Name = credit.Name,
            Role = credit.Character,
            Type = credit.Role switch
            {
                PersonRole.Actor => PersonKind.Actor,
                PersonRole.GuestStar => PersonKind.GuestStar,
                PersonRole.Director => PersonKind.Director,
                PersonRole.Writer => PersonKind.Writer,
                PersonRole.Producer => PersonKind.Producer,
                PersonRole.Composer => PersonKind.Composer,
                PersonRole.Creator => PersonKind.Creator,
                _ => PersonKind.Unknown,
            },
            SortOrder = credit.Order,
            ImageUrl = credit.ImageUrl?.AbsoluteUri,
        };

        if (credit.TmdbId is not null)
        {
            person.SetProviderId(MetadataProvider.Tmdb, credit.TmdbId);
        }

        return person;
    }

    private static void SetIds(BaseItem item, ExternalIds ids, MediaKind kind)
    {
        // Seasons and episodes are looked up by series ID and numbers, so only movies and series get a TMDB ID.
        if (ids.Tmdb is not null && kind is MediaKind.Movie or MediaKind.Series)
        {
            item.SetProviderId(MetadataProvider.Tmdb, ids.Tmdb);
        }

        if (ids.Imdb is not null)
        {
            item.SetProviderId(MetadataProvider.Imdb, ids.Imdb);
        }

        if (ids.Tvdb is not null)
        {
            item.SetProviderId(MetadataProvider.Tvdb, ids.Tvdb);
        }
    }
}
