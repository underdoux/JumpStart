using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Providers.Tvdb;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class TvdbAdapterTests : IDisposable
{
    private const string Token = "eyJhbGciOiJSUzI1NiJ9.SYNTHETIC.TOKEN";
    private readonly ProviderTestHost _host = new();
    private string? _loginBody;

    public TvdbAdapterTests()
    {
        // The body of a sent request is disposed afterwards, so it is read while the request is matched.
        _host.Handler.On(
            r =>
            {
                if (r.RequestUri!.AbsolutePath.EndsWith("/v4/login", StringComparison.Ordinal))
                {
                    _loginBody = r.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                }

                return false;
            },
            _ => throw new InvalidOperationException());
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Series_IsReadInTheLibrarysLanguage_WithIdsStatusAndGenres()
    {
        UseLogin();
        _host.Handler.On("/v4/series/81189/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "series-81189.json"));

        var id = await _host.Tvdb.FindIdAsync(MediaKind.Series, new ExternalIds { Tmdb = "1396", Tvdb = "81189" }, CancellationToken.None);
        var record = await _host.Tvdb.GetDetailsAsync(id!, Query(MediaKind.Series), CancellationToken.None);

        Assert.Equal("81189", id);
        Assert.Equal((MetadataSource.Tvdb, "en"), (record!.Source, record.Language));
        Assert.Equal(("81189", "tt0903747"), (record.Ids.Tvdb, record.Ids.Imdb));
        Assert.Equal("Breaking Bad", record.Title);
        Assert.Equal("A chemistry teacher becomes a drug manufacturer.", record.Overview);
        Assert.Equal((new DateOnly(2008, 1, 20), new DateOnly(2013, 9, 29)), (record.PremiereDate!.Value, record.EndDate!.Value));
        Assert.Equal((SeriesState.Ended, 47), (record.SeriesStatus, record.RuntimeMinutes!.Value));
        Assert.Equal(["Drama", "Crime"], record.Genres);
        Assert.Empty(record.Ratings);
        Assert.Contains("https://api4.thetvdb.com/v4/series/81189/extended?meta=translations&short=true", _host.Handler.RequestUris);
    }

    [Fact]
    public async Task Episode_UsesItsOwnTvdbId()
    {
        UseLogin();
        _host.Handler.On("/v4/episodes/349232/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "episode-349232.json"));
        var query = Query(MediaKind.Episode) with { SeasonNumber = 1, EpisodeNumber = 1 };

        var id = await _host.Tvdb.FindIdAsync(MediaKind.Episode, new ExternalIds { Tmdb = "62085", Tvdb = "349232" }, CancellationToken.None);
        var record = await _host.Tvdb.GetDetailsAsync(id!, query, CancellationToken.None);

        Assert.Equal(("Pilot", "Diagnosed with cancer, Walter White starts cooking."), (record!.Title, record.Overview));
        Assert.Equal((new DateOnly(2008, 1, 20), 58), (record.PremiereDate!.Value, record.RuntimeMinutes!.Value));
        Assert.Equal(("349232", "tt0959621"), (record.Ids.Tvdb, record.Ids.Imdb));
        Assert.Equal(SeriesState.Unknown, record.SeriesStatus);
        Assert.Null(record.EndDate);
    }

    [Fact]
    public async Task OtherLanguages_UseTheirTranslation_AndNeverTheOriginalName()
    {
        UseLogin();
        _host.Handler.On("/v4/series/81189/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "series-81189.json"));
        _host.Handler.On("/v4/series/424536/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "series-japanese.json"));

        var german = await _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Series) with { Language = "de" }, CancellationToken.None);
        var anime = await _host.Tvdb.GetDetailsAsync("424536", Query(MediaKind.Series), CancellationToken.None);
        var animeInJapanese = await _host.Tvdb.GetDetailsAsync("424536", Query(MediaKind.Series) with { Language = "ja" }, CancellationToken.None);

        Assert.Equal(("Breaking Bad (DE)", "Ein Chemielehrer wird Drogenhersteller.", "de"), (german!.Title, german.Overview, german.Language));
        Assert.Empty(german.Genres); // TheTVDB's genre names are English
        Assert.Null(anime!.Title);
        Assert.Null(anime.Overview);
        Assert.Equal((new DateOnly(2023, 9, 29), SeriesState.Continuing), (anime.PremiereDate!.Value, anime.SeriesStatus));
        Assert.Equal("葬送のフリーレン", animeInJapanese!.Title);
    }

    [Fact]
    public async Task SignsInOnce_WithKeyAndPinInTheBodyOnly_AndSendsTheTokenAsBearer()
    {
        UseLogin();
        _host.Handler.On("/v4/series/81189/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "series-81189.json"));
        _host.Handler.On("/v4/episodes/349232/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "episode-349232.json"));

        await _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Series), CancellationToken.None);
        await _host.Tvdb.GetDetailsAsync("349232", Query(MediaKind.Episode), CancellationToken.None);
        await _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Series), CancellationToken.None);

        var requests = _host.Handler.Requests.ToList();
        Assert.Equal(3, requests.Count); // one sign-in, two data requests; the repeat came from the cache
        Assert.Equal("https://api4.thetvdb.com/v4/login", requests[0].RequestUri!.AbsoluteUri);
        Assert.Equal("POST", requests[0].Method.Method);
        Assert.Equal("{\"apikey\":\"" + ProviderTestHost.TvdbKey + "\",\"pin\":\"" + ProviderTestHost.TvdbPin + "\"}", _loginBody);
        Assert.All(requests.Skip(1), r => Assert.Equal(("Bearer", Token), (r.Headers.Authorization!.Scheme, r.Headers.Authorization.Parameter!)));
        Assert.All(_host.Handler.RequestUris, u => Assert.DoesNotContain(ProviderTestHost.TvdbKey, u, StringComparison.Ordinal));
        Assert.DoesNotContain(_host.Cache.Entries, e => e.Key.Contains("login", StringComparison.Ordinal) || e.Value.Contains(Token, StringComparison.Ordinal));
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(ProviderTestHost.TvdbKey, StringComparison.Ordinal) || m.Contains(ProviderTestHost.TvdbPin, StringComparison.Ordinal) || m.Contains(Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutAPin_OnlyTheKeyIsSent()
    {
        using var host = new ProviderTestHost((SecretKind.TmdbApiKey, ProviderTestHost.TmdbKey), (SecretKind.TvdbApiKey, ProviderTestHost.TvdbKey));
        string? body = null;
        host.Handler.On(r => { body = r.Content!.ReadAsStringAsync().GetAwaiter().GetResult(); return true; }, _ => FakeHttpHandler.Json(HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "login.json")));

        Assert.True((await host.Tvdb.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Equal("{\"apikey\":\"" + ProviderTestHost.TvdbKey + "\"}", body);
    }

    [Fact]
    public async Task TokenIsRenewedAfterADay_AndWhenTheKeyChanges()
    {
        UseLogin();
        _host.Handler.On("/v4/series/", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "series-81189.json"));
        var refresh = Query(MediaKind.Series) with { RefreshCache = true };

        await _host.Tvdb.GetDetailsAsync("81189", refresh, CancellationToken.None);
        _host.Time.Now += TimeSpan.FromHours(23);
        await _host.Tvdb.GetDetailsAsync("81189", refresh, CancellationToken.None);
        _host.Time.Now += TimeSpan.FromHours(2);
        await _host.Tvdb.GetDetailsAsync("81189", refresh, CancellationToken.None);
        await _host.Secrets.SetSecretAsync(SecretKind.TvdbSubscriberPin, "NEWPIN", CancellationToken.None);
        await _host.Tvdb.GetDetailsAsync("81189", refresh, CancellationToken.None);

        Assert.Equal(3, _host.Handler.RequestUris.Count(u => u.EndsWith("/v4/login", StringComparison.Ordinal)));
        Assert.Contains("\"pin\":\"NEWPIN\"", _loginBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpiredToken_SignsInAgainOnce_ThenFailsPermanently()
    {
        UseLogin();
        _host.Handler.On("/v4/series/", HttpStatusCode.Unauthorized, "{\"status\":\"failure\"}");

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Series), CancellationToken.None));

        Assert.True(ex.IsPermanent);
        Assert.Equal(2, _host.Handler.RequestUris.Count(u => u.EndsWith("/v4/login", StringComparison.Ordinal)));
        Assert.Equal(2, _host.Handler.RequestUris.Count(u => u.Contains("/v4/series/", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RejectedSignIn_IsPermanent_WithAPlainMessage(HttpStatusCode status)
    {
        _host.Handler.On("/v4/login", status, "{\"status\":\"failure\",\"message\":\"Unauthorized\"}");

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Series), CancellationToken.None));
        var test = await _host.Tvdb.TestConnectionAsync(CancellationToken.None);

        Assert.True(ex.IsPermanent);
        Assert.Contains("subscriber PIN", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.TvdbKey, ex.Message, StringComparison.Ordinal);
        Assert.False(test.Success);
        Assert.DoesNotContain(_host.Handler.RequestUris, u => u.Contains("/v4/series/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConnectionTest_AlwaysSignsInFresh_AndNeedsAKey()
    {
        UseLogin();
        using var keyless = new ProviderTestHost((SecretKind.TmdbApiKey, ProviderTestHost.TmdbKey));

        Assert.True((await _host.Tvdb.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.True((await _host.Tvdb.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.False(keyless.Tvdb.IsConfigured);
        Assert.False((await keyless.Tvdb.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Empty(keyless.Handler.Requests);
    }

    [Fact]
    public async Task NotFound_IsNull_AndNotCached()
    {
        UseLogin();

        Assert.Null(await _host.Tvdb.GetDetailsAsync("999999999", Query(MediaKind.Series), CancellationToken.None));
        Assert.Empty(_host.Cache.Entries);
    }

    [Fact]
    public async Task TurnedOff_NeverSearches_AndHasNothingForMoviesOrSeasons()
    {
        Assert.True(_host.Tvdb.IsConfigured);
        _host.Configuration.Current.EnableTvdb = false;
        Assert.False(_host.Tvdb.IsConfigured);
        Assert.Empty(await _host.Tvdb.SearchAsync(Query(MediaKind.Series) with { Title = "Breaking Bad" }, CancellationToken.None));
        Assert.Null(await _host.Tvdb.FindIdAsync(MediaKind.Movie, new ExternalIds { Tvdb = "1" }, CancellationToken.None));
        Assert.Null(await _host.Tvdb.FindIdAsync(MediaKind.Season, new ExternalIds { Tvdb = "30272" }, CancellationToken.None));
        Assert.Null(await _host.Tvdb.FindIdAsync(MediaKind.Series, new ExternalIds { Imdb = "tt0903747" }, CancellationToken.None));
        Assert.Null(await _host.Tvdb.GetDetailsAsync("81189", Query(MediaKind.Movie), CancellationToken.None));
        Assert.Null(await _host.Tvdb.GetDetailsAsync("81x89", Query(MediaKind.Series), CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }

    [Fact]
    public async Task InTheEngine_TheTvdbEpisodeTitleAndDateWin_AndTmdbsOverviewStays()
    {
        UseLogin();
        _host.Handler.On("/3/tv/1399/season/1/episode/1", HttpStatusCode.OK, Fixtures.Read("providers", "tmdb", "tv-1399-season-1-episode-1.json"));
        _host.Handler.On("/v4/episodes/3254641/extended", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "episode-3254641.json"));
        var engine = new MetadataAggregationEngine([_host.Tmdb, _host.Tvdb], [], new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), new NoLength(), new CapturingLogger<MetadataAggregationEngine>());
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, SeasonNumber = 1, EpisodeNumber = 1, Language = "en" };

        var result = await engine.EnrichAsync(query, CancellationToken.None);

        var values = result!.Metadata.Values;
        Assert.Equal(("Winter Is Coming (TheTVDB)", new DateOnly(2011, 4, 18)), (values.Title, values.PremiereDate!.Value));
        Assert.NotEqual("An overview TheTVDB has too.", values.Overview);
        Assert.Contains(result.Metadata.Provenance, p => p.Field == MetadataFieldKey.Title && p.Source == MetadataSource.Tvdb);
    }

    [Theory]
    [InlineData("en", "eng")]
    [InlineData("de", "deu")]
    [InlineData("pt-BR", "por")]
    [InlineData("ja", "jpn")]
    [InlineData("", null)]
    [InlineData("not a language", null)]
    public void LanguageCodes_AreTheThreeLetterOnesTheTvdbUses(string language, string? expected)
    {
        Assert.Equal(expected, TvdbAdapter.ThreeLetter(language));
    }

    private static MediaQuery Query(MediaKind kind) => new() { Kind = kind, Language = "en" };

    private void UseLogin() => _host.Handler.On("/v4/login", HttpStatusCode.OK, Fixtures.Read("providers", "tvdb", "login.json"));

    private sealed class NoLength : IMediaLengthReader
    {
        public Task<TimeSpan?> ReadAsync(string path, CancellationToken cancellationToken) => Task.FromResult<TimeSpan?>(null);
    }
}
