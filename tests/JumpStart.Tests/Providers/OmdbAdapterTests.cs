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

public sealed class OmdbAdapterTests : IDisposable
{
    private static readonly ExternalIds _matrix = new() { Imdb = "tt0133093" };
    private readonly ProviderTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Ratings_AreParsedWithScalesAndVotes()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "omdb", "tt0133093.json"));

        var ratings = await _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);

        var imdb = ratings.Single(r => r.Source == RatingSource.Imdb);
        Assert.Equal((8.7, 10.0, 2_197_534L), (imdb.Score, imdb.MaxScore, imdb.Votes!.Value));
        Assert.Equal(new Uri("https://www.imdb.com/title/tt0133093/"), imdb.Url);
        Assert.Equal(83, ratings.Single(r => r.Source == RatingSource.RottenTomatoes).Score);
        Assert.Equal(73, ratings.Single(r => r.Source == RatingSource.Metacritic).Score);
        Assert.Equal(3, ratings.Count);
        Assert.All(ratings, r => Assert.Equal(MetadataSource.Omdb, r.Provider));
    }

    [Fact]
    public void Ratings_NotAvailable_AreSkipped()
    {
        var title = new JumpStart.Providers.Omdb.OmdbTitle
        {
            Response = "True",
            ImdbRating = "N/A",
            ImdbVotes = "N/A",
            Metascore = "N/A",
            Ratings = [new() { Source = "Rotten Tomatoes", Value = "N/A" }, new() { Source = "Metacritic", Value = "150/100" }],
        };

        Assert.Empty(JumpStart.Providers.Omdb.OmdbAdapter.Ratings(title, "tt0000001"));
    }

    [Fact]
    public async Task Details_AreNormalized()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "omdb", "tt0133093.json"));

        var record = await _host.Omdb.GetDetailsAsync("tt0133093", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None);

        Assert.Equal("The Matrix", record!.Title);
        Assert.Equal(new DateOnly(1999, 3, 31), record.PremiereDate);
        Assert.Equal(136, record.RuntimeMinutes);
        Assert.Equal(["Action", "Sci-Fi"], record.Genres);
        Assert.Equal("R", record.OfficialRating);
        Assert.Equal("en", record.Language);
    }

    [Fact]
    public async Task Key_GoesInTheQuery_ButNotIntoCacheOrLogs()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "omdb", "tt0133093.json"));

        await _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);
        await _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);

        Assert.Equal("https://www.omdbapi.com/?i=tt0133093&plot=full&apikey=" + ProviderTestHost.OmdbKey, Assert.Single(_host.Handler.RequestUris));
        Assert.DoesNotContain(ProviderTestHost.OmdbKey, Assert.Single(_host.Cache.Entries.Keys), StringComparison.Ordinal);
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(ProviderTestHost.OmdbKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DashboardRefresh_FetchesTheTitleAgain_AndRefillsTheCache()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "omdb", "tt0133093.json"));
        var query = new MediaQuery { Kind = MediaKind.Movie };

        await _host.Omdb.GetDetailsAsync("tt0133093", query, CancellationToken.None);
        await _host.Omdb.GetDetailsAsync("tt0133093", query with { RefreshCache = true }, CancellationToken.None);
        await _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None);

        Assert.Equal(2, _host.Handler.Requests.Count);
    }

    [Fact]
    public async Task NotFound_IsNull_AndNotCached()
    {
        _host.Handler.On("i=tt9999999", HttpStatusCode.OK, Fixtures.Read("providers", "omdb", "not-found.json"));

        Assert.Null(await _host.Omdb.GetDetailsAsync("tt9999999", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Empty(_host.Cache.Entries);
    }

    [Fact]
    public async Task LimitReached_PausesOmdbUntilMidnight()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.Unauthorized, Fixtures.Read("providers", "omdb", "limit-reached.json"));

        var first = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None));
        var second = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None));

        Assert.True(first.IsPermanent);
        Assert.True(second.IsPermanent);
        Assert.Single(_host.Handler.Requests); // the second call never left the server
        Assert.True(_host.Health.IsBlocked(MetadataSource.Omdb));
        var blockedUntil = _host.Health.Snapshot().Single().BlockedUntil!.Value;
        Assert.Equal(TimeSpan.Zero, blockedUntil.TimeOfDay);
    }

    [Fact]
    public async Task InvalidKey_IsPermanentFailure()
    {
        _host.Handler.On("i=tt0133093", HttpStatusCode.Unauthorized, Fixtures.Read("providers", "omdb", "invalid-key.json"));

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Omdb.GetRatingsAsync(MediaKind.Movie, _matrix, CancellationToken.None));

        Assert.True(ex.IsPermanent);
        Assert.DoesNotContain(ProviderTestHost.OmdbKey, ex.Message, StringComparison.Ordinal);
        Assert.False(_host.Health.IsBlocked(MetadataSource.Omdb));
    }

    [Fact]
    public async Task NeverSearches_AndHasNothingForSeasons()
    {
        Assert.Empty(await _host.Omdb.SearchAsync(new MediaQuery { Kind = MediaKind.Movie, Title = "The Matrix" }, CancellationToken.None));
        Assert.Null(await _host.Omdb.FindIdAsync(MediaKind.Season, _matrix, CancellationToken.None));
        Assert.Empty(await _host.Omdb.GetRatingsAsync(MediaKind.Season, _matrix, CancellationToken.None));
        Assert.Null(await _host.Omdb.GetDetailsAsync("not-an-id", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }
}
