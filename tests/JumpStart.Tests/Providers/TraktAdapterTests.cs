using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class TraktAdapterTests : IDisposable
{
    private static readonly ExternalIds _matrix = new() { Imdb = "tt0133093", Tmdb = "603" };
    private readonly ProviderTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task MovieRating_IsParsedWithVotesAndPageLink()
    {
        _host.Handler.On("/movies/tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "movie-tt0133093.json"));

        var rating = Assert.Single(await _host.Trakt.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None));

        Assert.Equal((RatingSource.Trakt, MetadataSource.Trakt), (rating.Source, rating.Provider));
        Assert.Equal((8.47, 10.0, 61_234L), (rating.Score, rating.MaxScore, rating.Votes!.Value));
        Assert.Equal(new Uri("https://trakt.tv/movies/the-matrix-1999"), rating.Url);
        Assert.Equal("https://api.trakt.tv/movies/tt0133093?extended=full", Assert.Single(_host.Handler.RequestUris));
    }

    [Fact]
    public async Task SeriesAndEpisodeRatings_UseTheirOwnEndpoints()
    {
        _host.Handler.On("/shows/tt0903747", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "show-tt0903747.json"));
        _host.Handler.On("/search/imdb/tt0959621", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "episode-tt0959621.json"));

        var series = Assert.Single(await _host.Trakt.GetRatingsAsync(MediaKind.Series, new ExternalIds { Imdb = "tt0903747" }, CancellationToken.None));
        var episode = Assert.Single(await _host.Trakt.GetRatingsAsync(MediaKind.Episode, new ExternalIds { Imdb = "tt0959621" }, CancellationToken.None));

        Assert.Equal((9.25, 98_765L), (series.Score, series.Votes!.Value));
        Assert.Equal(new Uri("https://trakt.tv/shows/breaking-bad"), series.Url);
        Assert.Equal((8.1, 23_456L), (episode.Score, episode.Votes!.Value));
        Assert.Equal(new Uri("https://trakt.tv/shows/breaking-bad/seasons/1/episodes/1"), episode.Url);
        Assert.Contains("https://api.trakt.tv/search/imdb/tt0959621?type=episode&extended=full", _host.Handler.RequestUris);
    }

    [Fact]
    public async Task WithoutImdbId_MoviesAreFoundByTmdbId()
    {
        _host.Handler.On("/search/tmdb/603", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "search-tmdb-603.json"));
        var ids = new ExternalIds { Tmdb = "603" };

        var itemId = await _host.Trakt.FindIdAsync(MediaKind.Movie, ids, CancellationToken.None);
        var record = await _host.Trakt.GetDetailsAsync(itemId!, new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None);

        Assert.Equal("tmdb:603", itemId);
        Assert.Equal(MetadataSource.Trakt, record!.Source);
        Assert.Equal(8.47, Assert.Single(record.Ratings).Score);
        Assert.Null(record.Title);
        Assert.Equal("https://api.trakt.tv/search/tmdb/603?type=movie&extended=full", Assert.Single(_host.Handler.RequestUris));
    }

    [Fact]
    public async Task ClientId_TravelsInAHeader_ButNotIntoUrlsCacheOrLogs()
    {
        _host.Handler.On("/movies/tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "movie-tt0133093.json"));

        await _host.Trakt.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);
        await _host.Trakt.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);

        var request = Assert.Single(_host.Handler.Requests);
        Assert.Equal(ProviderTestHost.TraktKey, Assert.Single(request.Headers.GetValues("trakt-api-key")));
        Assert.Equal("2", Assert.Single(request.Headers.GetValues("trakt-api-version")));
        Assert.DoesNotContain(ProviderTestHost.TraktKey, request.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.TraktKey, Assert.Single(_host.Cache.Entries.Keys), StringComparison.Ordinal);
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(ProviderTestHost.TraktKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnratedTitle_HasNoRating()
    {
        _host.Handler.On("/movies/tt9999999", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "movie-unrated.json"));

        Assert.Empty(await _host.Trakt.GetRatingsAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt9999999" }, CancellationToken.None));
    }

    [Fact]
    public async Task NotFound_IsNull_AndNotCached()
    {
        Assert.Null(await _host.Trakt.GetDetailsAsync("tt0000001", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Empty(await _host.Trakt.GetRatingsAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt0000001" }, CancellationToken.None));
        Assert.Empty(_host.Cache.Entries);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RejectedClientId_IsPermanentFailure(HttpStatusCode status)
    {
        _host.Handler.On("/movies/", status, "{}");

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Trakt.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None));
        var test = await _host.Trakt.TestConnectionAsync(CancellationToken.None);

        Assert.True(ex.IsPermanent);
        Assert.DoesNotContain(ProviderTestHost.TraktKey, ex.Message, StringComparison.Ordinal);
        Assert.False(test.Success);
        Assert.Contains("client ID", test.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectionTest_SkipsTheCache_AndNeedsAClientId()
    {
        _host.Handler.On("/movies/tt0111161", HttpStatusCode.OK, Fixtures.Read("providers", "trakt", "movie-tt0133093.json"));
        using var keyless = new ProviderTestHost((SecretKind.TmdbApiKey, ProviderTestHost.TmdbKey));

        Assert.True((await _host.Trakt.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.True((await _host.Trakt.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.False(keyless.Trakt.IsConfigured);
        Assert.False((await keyless.Trakt.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Empty(keyless.Handler.Requests);
    }

    [Fact]
    public async Task TurnedOff_IsNotConfigured()
    {
        Assert.True(_host.Trakt.IsConfigured);
        _host.Configuration.Current.EnableTrakt = false;
        Assert.False(_host.Trakt.IsConfigured);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task NeverSearches_AndHasNothingForSeasonsOrEpisodesWithoutImdbId()
    {
        Assert.Empty(await _host.Trakt.SearchAsync(new MediaQuery { Kind = MediaKind.Movie, Title = "The Matrix" }, CancellationToken.None));
        Assert.Null(await _host.Trakt.FindIdAsync(MediaKind.Season, _matrix, CancellationToken.None));
        Assert.Null(await _host.Trakt.FindIdAsync(MediaKind.Episode, new ExternalIds { Tmdb = "62085" }, CancellationToken.None));
        Assert.Empty(await _host.Trakt.GetRatingsAsync(MediaKind.Season, _matrix, CancellationToken.None));
        Assert.Null(await _host.Trakt.GetDetailsAsync("not-an-id", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Null(await _host.Trakt.GetDetailsAsync("tmdb:6x3", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }
}
