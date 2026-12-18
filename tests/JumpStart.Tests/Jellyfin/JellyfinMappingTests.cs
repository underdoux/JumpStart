using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Jellyfin;
using JumpStart.Ratings;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Xunit;

namespace JumpStart.Tests.Jellyfin;

public class JellyfinMappingTests
{
    [Fact]
    public void Query_FromMovieInfo()
    {
        var info = new MovieInfo
        {
            Name = "The Matrix",
            Year = 1999,
            Path = "/media/movies/The Matrix (1999)/The Matrix.mkv",
            MetadataLanguage = "pt-BR",
            MetadataCountryCode = "US",
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0133093", ["Tmdb"] = "603", ["Tvdb"] = "not-a-number" },
        };

        var query = LookupQueryFactory.Create(info);

        Assert.Equal(MediaKind.Movie, query.Kind);
        Assert.Equal(("The Matrix", 1999), (query.Title, query.Year));
        Assert.Equal(new ExternalIds { Imdb = "tt0133093", Tmdb = "603" }, query.Ids);
        Assert.Equal(("pt", "BR", "pt-BR"), (query.Language, query.Country, query.LanguageTag));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Query_RefreshesTheCache_OnlyForARefreshStartedFromTheDashboard(bool isAutomated, bool refreshCache)
    {
        var query = LookupQueryFactory.Create(new MovieInfo { Name = "The Matrix", IsAutomated = isAutomated });

        Assert.Equal(refreshCache, query.RefreshCache);
    }

    [Fact]
    public void Query_FromEpisodeInfo_CarriesSeriesIdsAndNumbers()
    {
        var info = new EpisodeInfo
        {
            IndexNumber = 2,
            ParentIndexNumber = 1,
            SeriesProviderIds = new Dictionary<string, string> { ["Tmdb"] = "1399" },
        };

        var query = LookupQueryFactory.Create(info);

        Assert.Equal((MediaKind.Episode, 1, 2, "1399", "en"), (query.Kind, query.SeasonNumber!.Value, query.EpisodeNumber!.Value, query.SeriesIds.Tmdb, query.Language));
    }

    [Fact]
    public void Result_SetsOnlyFieldsWithValues_AndPeople()
    {
        var values = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Tmdb = "603", Imdb = "tt0133093" },
            Title = "The Matrix",
            PremiereDate = new DateOnly(1999, 3, 31),
            RuntimeMinutes = 136,
            Genres = ["Action"],
            Studios = ["Village Roadshow Pictures"],
            CollectionName = "The Matrix Collection",
            CollectionId = "2344",
            People =
            [
                new PersonCredit("Keanu Reeves", PersonRole.Actor) { Character = "Neo", Order = 0, TmdbId = "6384", ImageUrl = new Uri("https://image.tmdb.org/t/p/original/k.jpg") },
                new PersonCredit("Lana Wachowski", PersonRole.Director) { Character = "Director" },
            ],
        };
        var result = new EnrichmentResult
        {
            SubjectKey = "movie:tmdb:603",
            Confidence = new ConfidenceScore(100),
            IdentifiedById = true,
            Metadata = new MergedMetadata(values, []),
            Ratings = [],
            UnifiedScore = new UnifiedScoreResult(null, [], 0),
            CommunityRating = 8.7f,
            CriticRating = 83f,
        };

        var mapped = JellyfinMapper.ToResult<Movie>(result, new MediaQuery { Kind = MediaKind.Movie, Language = "en" }, "Jump Start");
        var movie = mapped.Item;

        Assert.True(mapped.HasMetadata);
        Assert.True(mapped.QueriedById);
        Assert.Equal("The Matrix", movie.Name);
        Assert.Null(movie.Overview);
        Assert.Equal(new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc), movie.PremiereDate);
        Assert.Equal(1999, movie.ProductionYear);
        Assert.Equal(TimeSpan.FromMinutes(136).Ticks, movie.RunTimeTicks);
        Assert.Equal(["Action"], movie.Genres);
        Assert.Equal(["Village Roadshow Pictures"], movie.Studios);
        Assert.Equal((8.7f, 83f), (movie.CommunityRating!.Value, movie.CriticRating!.Value));
        Assert.Equal("603", movie.GetProviderId(MetadataProvider.Tmdb));
        Assert.Equal("tt0133093", movie.GetProviderId(MetadataProvider.Imdb));
        Assert.Equal("2344", movie.GetProviderId(MetadataProvider.TmdbCollection));
        Assert.Equal("The Matrix Collection", movie.CollectionName);

        Assert.Equal([PersonKind.Actor, PersonKind.Director], mapped.People.Select(p => p.Type));
        Assert.Equal("Neo", mapped.People[0].Role);
        Assert.Equal("6384", mapped.People[0].GetProviderId(MetadataProvider.Tmdb));
        Assert.Equal("https://image.tmdb.org/t/p/original/k.jpg", mapped.People[0].ImageUrl);
    }

    [Fact]
    public void Result_Episode_SetsNumbers_ButNoTmdbId()
    {
        var values = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Ids = new ExternalIds { Tmdb = "63056", Imdb = "tt1480055" }, Title = "Winter Is Coming" };
        var result = new EnrichmentResult
        {
            SubjectKey = "episode:tmdb:1399:1:1",
            Confidence = new ConfidenceScore(100),
            IdentifiedById = true,
            Metadata = new MergedMetadata(values, []),
            Ratings = [],
            UnifiedScore = new UnifiedScoreResult(null, [], 0),
        };

        var episode = JellyfinMapper.ToResult<Episode>(result, new MediaQuery { Kind = MediaKind.Episode, SeasonNumber = 1, EpisodeNumber = 1 }, "Jump Start").Item;

        Assert.Equal((1, 1), (episode.ParentIndexNumber!.Value, episode.IndexNumber!.Value));
        Assert.Null(episode.GetProviderId(MetadataProvider.Tmdb));
        Assert.Equal("tt1480055", episode.GetProviderId(MetadataProvider.Imdb));
    }

    [Fact]
    public void SubjectKey_FromItems()
    {
        var movie = new Movie();
        movie.SetProviderId(MetadataProvider.Tmdb, "603");
        Assert.Equal("movie:tmdb:603", SubjectKeys.ForItem(movie));

        var unidentified = new Movie();
        Assert.Null(SubjectKeys.ForItem(unidentified));

        var series = new Series();
        series.SetProviderId(MetadataProvider.Tmdb, "1399");
        Assert.Equal("series:tmdb:1399", SubjectKeys.ForItem(series));
    }
}
