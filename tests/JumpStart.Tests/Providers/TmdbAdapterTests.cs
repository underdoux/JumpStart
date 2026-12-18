using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class TmdbAdapterTests : IDisposable
{
    private readonly ProviderTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Movie_IsNormalized()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        var record = await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);

        Assert.NotNull(record);
        Assert.Equal("The Matrix", record.Title);
        Assert.Equal("en", record.OriginalLanguage);
        Assert.Equal(new ExternalIds { Tmdb = "603", Imdb = "tt0133093" }, record.Ids);
        Assert.Equal(new DateOnly(1999, 3, 31), record.PremiereDate);
        Assert.Equal(136, record.RuntimeMinutes);
        Assert.Equal("R", record.OfficialRating); // US theatrical, skipping the empty premiere certification
        Assert.Equal("The Matrix Collection", record.CollectionName);
        Assert.Equal("2344", record.CollectionId);
        Assert.Equal(["Australia", "United States of America"], record.ProductionLocations);
        Assert.Equal(["artificial intelligence (a.i.)", "dystopia"], record.Tags);
        Assert.Equal(["Matrix"], record.AlternativeTitles);
        Assert.False(record.IsAnimation);
        Assert.Equal(new Uri("https://www.warnerbros.com/movies/matrix"), record.HomePage);

        var rating = Assert.Single(record.Ratings);
        Assert.Equal((RatingSource.Tmdb, 8.2, 10.0, 26_000L), (rating.Source, rating.Score, rating.MaxScore, rating.Votes!.Value));
    }

    [Fact]
    public async Task Movie_PeopleKeepRolesAndOrder_UnknownJobsDropped()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        var people = (await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None))!.People;

        Assert.Equal(["Keanu Reeves", "Laurence Fishburne", "Carrie-Anne Moss"], people.Where(p => p.Role == PersonRole.Actor).Select(p => p.Name));
        Assert.Equal("Thomas A. Anderson / Neo", people[0].Character);
        Assert.Equal(new Uri("https://image.tmdb.org/t/p/original/4D0PpNI0kmP58hgrwGC3wCjxhnm.jpg"), people[0].ImageUrl);
        Assert.Equal(2, people.Count(p => p.Role == PersonRole.Director));
        Assert.Contains(people, p => p.Role == PersonRole.Writer && p.Name == "Lana Wachowski");
        Assert.Contains(people, p => p.Role == PersonRole.Producer);
        Assert.Contains(people, p => p.Role == PersonRole.Composer);
        Assert.DoesNotContain(people, p => p.Name == "Somebody Else");
    }

    [Fact]
    public async Task Movie_Artwork_HasKindsAndLanguages()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        var artwork = (await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None))!.Artwork;

        Assert.Equal([ArtworkKind.Primary, ArtworkKind.Backdrop, ArtworkKind.Logo], artwork.Select(a => a.Kind));
        Assert.Null(artwork[1].Language);
        Assert.All(artwork, a => Assert.Equal("image.tmdb.org", a.Url.Host));
    }

    [Fact]
    public async Task Movie_Certification_UsesTheRequestedCountryWithPrefix()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        var german = await _host.Tmdb.GetDetailsAsync("603", Movie() with { Language = "de", Country = "DE" }, CancellationToken.None);
        var french = await _host.Tmdb.GetDetailsAsync("603", Movie() with { Language = "fr", Country = "FR" }, CancellationToken.None);

        Assert.Equal("DE-16", german!.OfficialRating);
        Assert.Equal("R", french!.OfficialRating); // no French rating: US fallback
    }

    [Fact]
    public async Task Request_SendsLanguageAndAppendsDetails()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        await _host.Tmdb.GetDetailsAsync("603", Movie() with { Language = "pt", Country = "BR" }, CancellationToken.None);

        var uri = Assert.Single(_host.Handler.RequestUris);
        Assert.Contains("language=pt-BR", uri, StringComparison.Ordinal);
        Assert.Contains("append_to_response=credits,release_dates,images,keywords,alternative_titles,external_ids", uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task V3Key_GoesInTheQuery_ButNeverIntoTheCacheKey()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);

        Assert.Contains("api_key=" + ProviderTestHost.TmdbKey, Assert.Single(_host.Handler.RequestUris), StringComparison.Ordinal);
        Assert.Null(_host.Handler.Requests.Single().Headers.Authorization);
        var key = Assert.Single(_host.Cache.Entries.Keys);
        Assert.DoesNotContain(ProviderTestHost.TmdbKey, key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAccessToken_GoesInTheAuthorizationHeader()
    {
        const string Token = "eyJhbGciOiJIUzI1NiJ9.e30.signature";
        using var host = new ProviderTestHost((SecretKind.TmdbApiKey, Token));
        host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        await host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);

        var request = host.Handler.Requests.Single();
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.DoesNotContain(Token, request.RequestUri!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Details_AreCached()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);
        var second = await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);

        Assert.Equal("The Matrix", second!.Title);
        Assert.Single(_host.Handler.Requests);
    }

    [Fact]
    public async Task Search_WithYear_FallsBackToNoYearWhenEmpty()
    {
        _host.Handler
            .On("year=2020", HttpStatusCode.OK, "{\"results\":[]}")
            .On("/3/search/movie?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "search-movie-dune.json"));

        var results = await _host.Tmdb.SearchAsync(Movie("Dune", 2020), CancellationToken.None);

        Assert.Equal(3, results.Count);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.Equal(2021, results[0].Year);
        Assert.Equal(new Uri("https://image.tmdb.org/t/p/original/d5NXSklXo0qyIYkgV94XAgMIckC.jpg"), results[0].ImageUrl);
    }

    [Fact]
    public async Task Search_EscapesTheTitle()
    {
        _host.Handler.On("/3/search/movie?", HttpStatusCode.OK, "{\"results\":[]}");

        await _host.Tmdb.SearchAsync(Movie("Fast & Furious?", null), CancellationToken.None);

        Assert.Contains("query=Fast%20%26%20Furious%3F&", Assert.Single(_host.Handler.RequestUris), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_ByImdbId()
    {
        _host.Handler.On("/3/find/tt0133093?external_source=imdb_id", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "find-tt0133093.json"));

        Assert.Equal("603", await _host.Tmdb.FindIdAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt0133093" }, CancellationToken.None));
        Assert.Null(await _host.Tmdb.FindIdAsync(MediaKind.Series, new ExternalIds { Imdb = "tt0133093" }, CancellationToken.None));
    }

    [Fact]
    public async Task DashboardRefresh_FetchesTheDetailsAgain_AndRefillsTheCache()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "movie-603.json"));

        await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);
        await _host.Tmdb.GetDetailsAsync("603", Movie() with { RefreshCache = true }, CancellationToken.None);
        await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);

        Assert.Equal(2, _host.Handler.Requests.Count);
    }

    [Fact]
    public async Task DashboardRefresh_SearchesAgain()
    {
        _host.Handler.On("/3/search/movie?", HttpStatusCode.OK, "{\"results\":[]}");

        await _host.Tmdb.SearchAsync(Movie("Dune"), CancellationToken.None);
        await _host.Tmdb.SearchAsync(Movie("Dune") with { RefreshCache = true }, CancellationToken.None);

        Assert.Equal(2, _host.Handler.Requests.Count);
    }

    [Theory]
    [InlineData("Ended", 30)]
    [InlineData("Canceled", 30)]
    [InlineData("Returning Series", 3)]
    public async Task SeasonsAndEpisodes_OfAnEndedSeries_AreCachedLonger(string status, int days)
    {
        var series = Fixtures.Read("providers", "tmdb", "tv-1399.json").Replace("\"status\": \"Ended\"", "\"status\": \"" + status + "\"", StringComparison.Ordinal);
        Assert.Contains("\"status\": \"" + status + "\"", series, StringComparison.Ordinal);
        SeasonAndEpisodeRoutes(series);

        await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Season, SeasonNumber = 1 }, CancellationToken.None);
        await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Episode, SeasonNumber = 1, EpisodeNumber = 1 }, CancellationToken.None);

        var cached = _host.Cache.TimesToLive.Where(e => e.Key.Contains("/season/", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, cached.Count);
        Assert.All(cached, e => Assert.Equal(TimeSpan.FromDays(days), e.Value));
        Assert.Single(_host.Handler.RequestUris, u => u.Contains("/3/tv/1399?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SeasonsAndEpisodes_WithoutSeriesDetails_KeepTheShortCache()
    {
        _host.Handler.On("/3/tv/1399/season/1?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1.json"));

        await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Season, SeasonNumber = 1 }, CancellationToken.None);

        var cached = Assert.Single(_host.Cache.TimesToLive);
        Assert.Equal(TimeSpan.FromDays(3), cached.Value);
    }

    [Fact]
    public async Task DashboardRefreshOfEpisodes_FetchesEachEpisodeAgain_ButTheSeriesStatusOnlyOnce()
    {
        SeasonAndEpisodeRoutes(Fixtures.Read("providers", "tmdb", "tv-1399.json"));
        var episode = new MediaQuery { Kind = MediaKind.Episode, SeasonNumber = 1, EpisodeNumber = 1, RefreshCache = true };

        await _host.Tmdb.GetDetailsAsync("1399", episode, CancellationToken.None);
        await _host.Tmdb.GetDetailsAsync("1399", episode, CancellationToken.None);

        Assert.Equal(2, _host.Handler.RequestUris.Count(u => u.Contains("/episode/1?", StringComparison.Ordinal)));
        Assert.Single(_host.Handler.RequestUris, u => u.Contains("/3/tv/1399?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Series_IsNormalized()
    {
        _host.Handler.On("/3/tv/1399?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399.json"));

        var record = await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Series }, CancellationToken.None);

        Assert.Equal(new ExternalIds { Tmdb = "1399", Imdb = "tt0944947", Tvdb = "121361" }, record!.Ids);
        Assert.Equal("en", record.OriginalLanguage);
        Assert.Equal(SeriesState.Ended, record.SeriesStatus);
        Assert.Equal(new DateOnly(2019, 5, 19), record.EndDate);
        Assert.Equal(["HBO"], record.Studios);
        Assert.Equal("TV-MA", record.OfficialRating);
        Assert.Null(record.RuntimeMinutes);
        Assert.Equal(2, record.People.Count(p => p.Role == PersonRole.Creator));
        Assert.Equal(["war"], record.Tags);
        Assert.Equal(["A Guerra dos Tronos"], record.AlternativeTitles);
        Assert.False(record.IsAnimation);
    }

    [Fact]
    public async Task AnimationGenre_MarksTheRecordAsAnimation()
    {
        var movie = Fixtures.Read("providers", "tmdb", "movie-603.json").Replace("\"genres\": [", "\"genres\": [ { \"id\": 16, \"name\": \"Animation\" },", StringComparison.Ordinal);
        var series = Fixtures.Read("providers", "tmdb", "tv-1399.json").Replace("\"genres\": [", "\"genres\": [ { \"id\": 16, \"name\": \"Animation\" },", StringComparison.Ordinal);
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, movie);
        _host.Handler.On("/3/tv/1399?", HttpStatusCode.OK, series);

        var movieRecord = await _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None);
        var seriesRecord = await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Series }, CancellationToken.None);

        Assert.True(movieRecord!.IsAnimation);
        Assert.True(seriesRecord!.IsAnimation);
    }

    [Fact]
    public async Task Season_And_Episode_UseSeriesIdAndNumbers()
    {
        _host.Handler
            .On("/3/tv/1399/season/1/episode/1?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1-episode-1.json"))
            .On("/3/tv/1399/season/1?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1.json"));

        var season = await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Season, SeasonNumber = 1 }, CancellationToken.None);
        var episode = await _host.Tmdb.GetDetailsAsync("1399", new MediaQuery { Kind = MediaKind.Episode, SeasonNumber = 1, EpisodeNumber = 1 }, CancellationToken.None);

        Assert.Equal("Season 1", season!.Title);
        Assert.Equal("364731", season.Ids.Tvdb);
        Assert.Equal("Winter Is Coming", episode!.Title);
        Assert.Equal(62, episode.RuntimeMinutes);
        Assert.Equal("tt1480055", episode.Ids.Imdb);
        Assert.Contains(episode.People, p => p.Role == PersonRole.GuestStar && p.Name == "Jason Momoa");
        Assert.Contains(episode.People, p => p.Role == PersonRole.Director);
        Assert.Equal(ArtworkKind.Primary, Assert.Single(episode.Artwork).Kind);
        Assert.Equal(new Uri("https://www.themoviedb.org/tv/1399/season/1/episode/1"), Assert.Single(episode.Ratings).Url);
    }

    [Fact]
    public async Task NotFound_IsNull()
    {
        Assert.Null(await _host.Tmdb.GetDetailsAsync("12345", Movie(), CancellationToken.None));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("../603")]
    public async Task InvalidId_IsNullWithoutRequest(string id)
    {
        Assert.Null(await _host.Tmdb.GetDetailsAsync(id, Movie(), CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }

    [Fact]
    public async Task RejectedKey_IsPermanentFailure_WithoutTheKeyInTheMessage()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.Unauthorized, "{\"status_code\":7,\"status_message\":\"Invalid API key\"}");

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None));

        Assert.True(ex.IsPermanent);
        Assert.DoesNotContain(ProviderTestHost.TmdbKey, ex.Message, StringComparison.Ordinal);
        Assert.Single(_host.Handler.Requests); // 401 is not retried
    }

    [Fact]
    public async Task MalformedJson_IsAProviderFailure()
    {
        _host.Handler.On("/3/movie/603?", HttpStatusCode.OK, "<html>maintenance</html>");

        await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Tmdb.GetDetailsAsync("603", Movie(), CancellationToken.None));
    }

    [Fact]
    public async Task TestConnection_ReportsResult()
    {
        _host.Handler.On("/3/configuration", HttpStatusCode.OK, "{}");
        Assert.True((await _host.Tmdb.TestConnectionAsync(CancellationToken.None)).Success);

        using var noKey = new ProviderTestHost((SecretKind.OmdbApiKey, "x"));
        var result = await noKey.Tmdb.TestConnectionAsync(CancellationToken.None);
        Assert.False(result.Success);
        Assert.Empty(noKey.Handler.Requests);
    }

    [Fact]
    public void IsConfigured_NeedsKeyAndEnabled()
    {
        Assert.True(_host.Tmdb.IsConfigured);
        _host.Configuration.Current.EnableTmdb = false;
        Assert.False(_host.Tmdb.IsConfigured);
    }

    [Theory]
    [InlineData("2021-01-04", 2, 1)] // first day of season 2
    [InlineData("2020-12-31", 1, 2)] // before season 2 started
    [InlineData("2021-12-28", 2, 4)] // TMDB dates season 3 too early; the season before has the episode
    public async Task EpisodeByAirDate_IsFoundInTheSeasonThatAiredThen(string day, int season, int episode)
    {
        DailyShowRoutes();

        var found = await _host.Tmdb.FindEpisodeByAirDateAsync("500", DateOnly.Parse(day, CultureInfo.InvariantCulture), new MediaQuery { Kind = MediaKind.Episode }, CancellationToken.None);

        Assert.Equal(new EpisodeAddress(season, episode), found);
        Assert.DoesNotContain(_host.Handler.RequestUris, u => u.Contains("/season/0?", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2021-01-05")] // two episodes that day
    [InlineData("2021-01-06")] // none that day
    [InlineData("2019-06-01")] // before the series began
    public async Task EpisodeByAirDate_WithoutExactlyOneEpisodeThatDay_IsNotFound(string day)
    {
        DailyShowRoutes();

        var found = await _host.Tmdb.FindEpisodeByAirDateAsync("500", DateOnly.Parse(day, CultureInfo.InvariantCulture), new MediaQuery { Kind = MediaKind.Episode }, CancellationToken.None);

        Assert.Null(found);
    }

    [Fact]
    public async Task EpisodeByAirDate_ChecksAtMostTwoSeasons()
    {
        DailyShowRoutes();

        await _host.Tmdb.FindEpisodeByAirDateAsync("500", new DateOnly(2022, 6, 1), new MediaQuery { Kind = MediaKind.Episode }, CancellationToken.None);

        Assert.Equal(2, _host.Handler.RequestUris.Count(u => u.Contains("/season/", StringComparison.Ordinal)));
    }

    private void DailyShowRoutes()
        => _host.Handler
            .On("/3/tv/500/season/1?", HttpStatusCode.OK, """
                {"id": 51, "season_number": 1, "air_date": "2020-01-06", "episodes": [
                  {"id": 5101, "season_number": 1, "episode_number": 1, "air_date": "2020-01-06"},
                  {"id": 5102, "season_number": 1, "episode_number": 2, "air_date": "2020-12-31"}]}
                """)
            .On("/3/tv/500/season/2?", HttpStatusCode.OK, """
                {"id": 52, "season_number": 2, "air_date": "2021-01-04", "episodes": [
                  {"id": 5201, "season_number": 2, "episode_number": 1, "air_date": "2021-01-04"},
                  {"id": 5202, "season_number": 2, "episode_number": 2, "air_date": "2021-01-05"},
                  {"id": 5203, "season_number": 2, "episode_number": 3, "air_date": "2021-01-05"},
                  {"id": 5204, "season_number": 2, "episode_number": 4, "air_date": "2021-12-28"}]}
                """)
            .On("/3/tv/500/season/3?", HttpStatusCode.OK, """
                {"id": 53, "season_number": 3, "air_date": "2021-12-20", "episodes": [
                  {"id": 5301, "season_number": 3, "episode_number": 1, "air_date": "2022-01-03"}]}
                """)
            .On("/3/tv/500?", HttpStatusCode.OK, """
                {"id": 500, "name": "A Daily Show", "status": "Returning Series", "seasons": [
                  {"season_number": 0, "air_date": "2019-01-01"},
                  {"season_number": 1, "air_date": "2020-01-06"},
                  {"season_number": 2, "air_date": "2021-01-04"},
                  {"season_number": 3, "air_date": "2021-12-20"}]}
                """);

    private void SeasonAndEpisodeRoutes(string series)
        => _host.Handler
            .On("/3/tv/1399/season/1/episode/1?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1-episode-1.json"))
            .On("/3/tv/1399/season/1?", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1.json"))
            .On("/3/tv/1399?", HttpStatusCode.OK, series);

    private static MediaQuery Movie(string? title = null, int? year = null) => new() { Kind = MediaKind.Movie, Title = title, Year = year };
}
