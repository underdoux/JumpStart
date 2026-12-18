using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Providers.AniList;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class AniListAdapterTests : IDisposable
{
    private static readonly ProviderRecord _yourName = new()
    {
        Source = MetadataSource.Tmdb,
        Kind = MediaKind.Movie,
        Title = "Your Name.",
        OriginalTitle = "君の名は。",
        OriginalLanguage = "ja",
        PremiereDate = new DateOnly(2016, 8, 26),
    };

    private readonly ProviderTestHost _host = new();
    private readonly ConcurrentQueue<JsonElement> _sent = new();

    public AniListAdapterTests()
    {
        _host.Configuration.Current.EnableAniList = true;

        // The request body is gone once the client is done with the request, so it is read while it is sent.
        _host.Handler.On(
            r =>
            {
                _sent.Enqueue(JsonDocument.Parse(r.Content!.ReadAsStringAsync().Result).RootElement.Clone());
                return false;
            },
            _ => throw new InvalidOperationException());
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task AnimeMovie_GetsTheScoreOfTheOneEntryWithItsName()
    {
        OnSearch("君の名は。", "search-kimi-no-na-wa.json");

        var rating = Assert.Single(await _host.AniList.GetRatingsByTitleAsync(_yourName, CancellationToken.None));

        Assert.Equal((RatingSource.AniList, MetadataSource.AniList), (rating.Source, rating.Provider));
        Assert.Equal((85.0, 100.0, 10_120L), (rating.Score, rating.MaxScore, rating.Votes!.Value));
        Assert.Equal(new Uri("https://anilist.co/anime/21519"), rating.Url);
        var request = Assert.Single(_host.Handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        var variables = Assert.Single(_sent).GetProperty("variables");
        Assert.Equal(["MOVIE"], variables.GetProperty("formats").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal((20149999, 20180000), (variables.GetProperty("from").GetInt32(), variables.GetProperty("to").GetInt32()));
    }

    [Fact]
    public async Task AnimeSeries_FallsBackToTheTranslatedName_AndIsCached()
    {
        OnSearch("Frieren: Beyond Journey's End", "search-frieren.json");
        var frieren = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Series,
            Title = "Frieren: Beyond Journey's End",
            OriginalTitle = "葬送のフリーレン 第1期",
            OriginalLanguage = "ja",
            PremiereDate = new DateOnly(2023, 9, 29),
        };

        var first = await _host.AniList.GetRatingsByTitleAsync(frieren, CancellationToken.None);
        var second = await _host.AniList.GetRatingsByTitleAsync(frieren, CancellationToken.None);

        Assert.Equal(90, Assert.Single(first).Score);
        Assert.Equal(first, second);
        Assert.Equal(["TV", "TV_SHORT", "ONA"], _sent.Last().GetProperty("variables").GetProperty("formats").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal(2, _host.Handler.Requests.Count); // original name (no match), then the translated one; the repeat came from the cache
    }

    [Fact]
    public async Task TwoEntriesWithTheName_GiveNoScore()
    {
        OnSearch("同じ名前", "search-two-same-name.json");
        var title = _yourName with { Kind = MediaKind.Series, Title = "Same Name", OriginalTitle = "同じ名前", PremiereDate = new DateOnly(2020, 4, 1) };

        Assert.Empty(await _host.AniList.GetRatingsByTitleAsync(title, CancellationToken.None));
    }

    [Fact]
    public async Task AnotherYear_GivesNoScore()
    {
        OnSearch("君の名は。", "search-kimi-no-na-wa.json");

        Assert.Empty(await _host.AniList.GetRatingsByTitleAsync(_yourName with { PremiereDate = new DateOnly(2019, 1, 1) }, CancellationToken.None));
    }

    [Theory]
    [InlineData("en", MediaKind.Movie)]
    [InlineData(null, MediaKind.Movie)]
    [InlineData("ja", MediaKind.Episode)]
    [InlineData("ja", MediaKind.Season)]
    public async Task NonAnimeTitlesAndOtherKinds_AreNeverSent(string? language, MediaKind kind)
    {
        var title = _yourName with { OriginalLanguage = language, Kind = kind };

        Assert.Empty(await _host.AniList.GetRatingsByTitleAsync(title, CancellationToken.None));
        Assert.Empty(await _host.AniList.GetRatingsAsync(kind, new ExternalIds { Imdb = "tt5311514" }, CancellationToken.None));
        Assert.Null(await _host.AniList.FindIdAsync(kind, new ExternalIds { Imdb = "tt5311514" }, CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }

    [Fact]
    public async Task OffByDefault()
    {
        using var host = new ProviderTestHost();

        Assert.False(host.AniList.IsConfigured);
        Assert.True(_host.AniList.IsConfigured);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ErrorAnswer_IsAFailure_NotAnEmptyResult()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.BadRequest, "{\"errors\":[{\"message\":\"Validation error\",\"status\":400}],\"data\":null}"));

        await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.AniList.GetRatingsByTitleAsync(_yourName, CancellationToken.None));
        Assert.Empty(_host.Cache.Entries);
    }

    [Fact]
    public async Task ConnectionTest_AsksForAKnownEntry_WithoutTheCache()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.OK, Fixtures.Read("providers", "anilist", "media-1.json")));

        Assert.True((await _host.AniList.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.True((await _host.AniList.TestConnectionAsync(CancellationToken.None)).Success);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.Empty(_host.Cache.Entries);
    }

    [Theory]
    [InlineData("Frieren: Beyond Journey’s End", "frierenbeyondjourneysend")]
    [InlineData("ＦＲＩＥＲＥＮ", "frieren")]
    [InlineData("君の名は。", "君の名は")]
    [InlineData(" - ", "")]
    public void Names_AreComparedWithoutPunctuationCaseOrWidth(string name, string expected)
        => Assert.Equal(expected, AniListAdapter.Normalize(name));

    private static JsonElement Variables(HttpRequestMessage request)
        => JsonDocument.Parse(request.Content!.ReadAsStringAsync().Result).RootElement.GetProperty("variables");

    private void OnSearch(string search, string fixture)
    {
        _host.Handler.On(
            r => r.Method == HttpMethod.Post && Variables(r).TryGetProperty("search", out var s) && s.GetString() == search,
            _ => FakeHttpHandler.Json(HttpStatusCode.OK, Fixtures.Read("providers", "anilist", fixture)));
        _host.Handler.On(r => r.Method == HttpMethod.Post, _ => FakeHttpHandler.Json(HttpStatusCode.OK, Fixtures.Read("providers", "anilist", "search-empty.json")));
    }
}
