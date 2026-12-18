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

public sealed class FanartTvAdapterTests : IDisposable
{
    private const string AssetBase = "https://assets.fanart.tv/fanart/";
    private readonly ProviderTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task MovieImages_AreMappedToJellyfinKinds_OverHttps_MostLikedFirst()
    {
        _host.Handler.On("/v3/movies/603", HttpStatusCode.OK, Fixtures.Read("providers", "fanarttv", "movie-603.json"));

        var artwork = await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt0133093", Tmdb = "603" }, CancellationToken.None);

        Assert.All(artwork, a => Assert.Equal(MetadataSource.FanartTv, a.Source));
        Assert.All(artwork, a => Assert.StartsWith(AssetBase, a.Url.AbsoluteUri, StringComparison.Ordinal));
        Assert.Equal(
            [ArtworkKind.Primary, ArtworkKind.Backdrop, ArtworkKind.Logo, ArtworkKind.Logo, ArtworkKind.Banner, ArtworkKind.Thumb, ArtworkKind.ClearArt, ArtworkKind.Disc],
            artwork.Select(a => a.Kind));
        var logos = artwork.Where(a => a.Kind == ArtworkKind.Logo).ToList();
        Assert.Equal([("de", 12), ("en", 4)], logos.Select(l => (l.Language!, l.VoteCount!.Value)));
        Assert.Null(artwork.Single(a => a.Kind == ArtworkKind.Backdrop).Language);
        Assert.Null(artwork.Single(a => a.Kind == ArtworkKind.ClearArt).Language);
        Assert.DoesNotContain(artwork, a => a.Url.AbsoluteUri.Contains("characterart", StringComparison.Ordinal) || a.Url.Host == "evil.example");
    }

    [Fact]
    public async Task SeriesImages_AreFoundByTvdbId_WithoutSeasonPosters()
    {
        _host.Handler.On("/v3/tv/81189", HttpStatusCode.OK, Fixtures.Read("providers", "fanarttv", "tv-81189.json"));

        var artwork = await _host.FanartTv.GetArtworkAsync(MediaKind.Series, new ExternalIds { Tmdb = "1396", Tvdb = "81189" }, CancellationToken.None);

        Assert.Equal(
            [ArtworkKind.Primary, ArtworkKind.Backdrop, ArtworkKind.Logo, ArtworkKind.Banner, ArtworkKind.Thumb, ArtworkKind.ClearArt],
            artwork.Select(a => a.Kind));
        Assert.DoesNotContain(artwork, a => a.Url.AbsoluteUri.Contains("seasonposter", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MoviesWithoutTmdbId_UseImdbId_SeriesNeedTvdb_AndSeasonsAndEpisodesHaveNone()
    {
        _host.Handler.On("/v3/movies/tt0133093", HttpStatusCode.OK, Fixtures.Read("providers", "fanarttv", "movie-603.json"));

        Assert.NotEmpty(await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt0133093" }, CancellationToken.None));
        Assert.Empty(await _host.FanartTv.GetArtworkAsync(MediaKind.Series, new ExternalIds { Imdb = "tt0903747", Tmdb = "1396" }, CancellationToken.None));
        Assert.Empty(await _host.FanartTv.GetArtworkAsync(MediaKind.Season, new ExternalIds { Tvdb = "81189" }, CancellationToken.None));
        Assert.Empty(await _host.FanartTv.GetArtworkAsync(MediaKind.Episode, new ExternalIds { Tvdb = "349232" }, CancellationToken.None));
        Assert.Single(_host.Handler.Requests);
    }

    [Fact]
    public async Task Keys_TravelOnlyInTheSentAddress_NotIntoCacheOrLogs()
    {
        await _host.Secrets.SetSecretAsync(SecretKind.FanartTvPersonalKey, "fanartPERSONALkey42", CancellationToken.None);
        _host.Handler.On("/v3/movies/603", HttpStatusCode.OK, Fixtures.Read("providers", "fanarttv", "movie-603.json"));
        var ids = new ExternalIds { Tmdb = "603" };

        await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, ids, CancellationToken.None);
        await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, ids, CancellationToken.None);

        var request = Assert.Single(_host.Handler.Requests);
        Assert.Equal("https://webservice.fanart.tv/v3/movies/603?api_key=" + ProviderTestHost.FanartKey + "&client_key=fanartPERSONALkey42", request.RequestUri!.AbsoluteUri);
        var key = Assert.Single(_host.Cache.Entries.Keys);
        Assert.DoesNotContain(ProviderTestHost.FanartKey, key, StringComparison.Ordinal);
        Assert.DoesNotContain("fanartPERSONALkey42", key, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromDays(3), Assert.Single(_host.Cache.TimesToLive.Values));
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(ProviderTestHost.FanartKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NotFound_IsEmpty_AndNotCached()
    {
        Assert.Empty(await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, new ExternalIds { Tmdb = "999999999" }, CancellationToken.None));
        Assert.Empty(_host.Cache.Entries);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RejectedKey_IsPermanentFailure(HttpStatusCode status)
    {
        _host.Handler.On("/v3/movies/", status, "{\"status\":\"error\",\"error message\":\"Not authorized\"}");

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.FanartTv.GetArtworkAsync(MediaKind.Movie, new ExternalIds { Tmdb = "603" }, CancellationToken.None));
        var test = await _host.FanartTv.TestConnectionAsync(CancellationToken.None);

        Assert.True(ex.IsPermanent);
        Assert.DoesNotContain(ProviderTestHost.FanartKey, ex.Message, StringComparison.Ordinal);
        Assert.False(test.Success);
        Assert.Contains("API key", test.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectionTest_SkipsTheCache_AndNeedsAKey()
    {
        _host.Handler.On("/v3/movies/603", HttpStatusCode.OK, Fixtures.Read("providers", "fanarttv", "movie-603.json"));
        using var keyless = new ProviderTestHost((SecretKind.TmdbApiKey, ProviderTestHost.TmdbKey));

        Assert.True((await _host.FanartTv.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.True((await _host.FanartTv.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.False(keyless.FanartTv.IsConfigured);
        Assert.False((await keyless.FanartTv.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Empty(keyless.Handler.Requests);
    }

    [Fact]
    public async Task TurnedOff_IsNotConfigured_AndItNeverSearchesOrIdentifies()
    {
        Assert.True(_host.FanartTv.IsConfigured);
        _host.Configuration.Current.EnableFanartTv = false;
        Assert.False(_host.FanartTv.IsConfigured);
        Assert.Empty(await _host.FanartTv.SearchAsync(new MediaQuery { Kind = MediaKind.Movie, Title = "The Matrix" }, CancellationToken.None));
        Assert.Null(await _host.FanartTv.FindIdAsync(MediaKind.Movie, new ExternalIds { Tmdb = "603" }, CancellationToken.None));
        Assert.Null(await _host.FanartTv.GetDetailsAsync("603", new MediaQuery { Kind = MediaKind.Movie }, CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"movieposter\": \"oops\"}")]
    [InlineData("{\"movieposter\": [{\"url\": 5}, {\"url\": \"ftp://assets.fanart.tv/x.jpg\"}, null]}")]
    public async Task OddAnswers_GiveNoImages(string body)
    {
        _host.Handler.On("/v3/movies/603", HttpStatusCode.OK, body);

        Assert.Empty(await _host.FanartTv.GetArtworkAsync(MediaKind.Movie, new ExternalIds { Tmdb = "603" }, CancellationToken.None));
    }
}
