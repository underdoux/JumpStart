using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Aggregation;

public class MetadataAggregationEngineTests
{
    private readonly InMemoryEnrichmentStore _store = new();
    private readonly FakeAdapter _tmdb = new(MetadataSource.Tmdb);
    private readonly FakeAdapter _omdb = new(MetadataSource.Omdb);
    private readonly FakeLengthReader _lengths = new();

    public MetadataAggregationEngineTests()
    {
        _tmdb.Details["603"] = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Tmdb = "603", Imdb = "tt0133093" },
            Title = "The Matrix",
            PremiereDate = new DateOnly(1999, 3, 31),
            Ratings = [new ProviderRating(RatingSource.Tmdb, MetadataSource.Tmdb, 8.2, 10) { Votes = 26_000 }],
            People = Enumerable.Range(0, 30).Select(i => new PersonCredit("Actor " + i, PersonRole.Actor)).Append(new PersonCredit("Director", PersonRole.Director)).ToList(),
        };
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "603", "The Matrix") { Year = 1999 }];
        _tmdb.Find["tt0133093"] = "603";
        _omdb.Details["tt0133093"] = new ProviderRecord
        {
            Source = MetadataSource.Omdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Imdb = "tt0133093" },
            Overview = "Plot from OMDb.",
            Ratings =
            [
                new ProviderRating(RatingSource.Imdb, MetadataSource.Omdb, 8.7, 10) { Votes = 2_000_000 },
                new ProviderRating(RatingSource.RottenTomatoes, MetadataSource.Omdb, 83, 100),
            ],
        };
    }

    [Fact]
    public async Task Enrich_ByTmdbId_IsExactAndMergesSecondaryProviders()
    {
        var result = await Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(100, result.Confidence.Value);
        Assert.True(result.IdentifiedById);
        Assert.Equal("movie:tmdb:603", result.SubjectKey);
        Assert.Equal("Plot from OMDb.", result.Metadata.Values.Overview);
        Assert.Equal(8.7f, result.CommunityRating); // IMDb preferred
        Assert.Equal(83f, result.CriticRating);
        Assert.Equal([RatingSource.Tmdb, RatingSource.Imdb, RatingSource.RottenTomatoes], result.Ratings.Select(r => r.Source));
        Assert.True(_store.Enrichments.ContainsKey("movie:tmdb:603"));
    }

    [Fact]
    public async Task Enrich_ByImdbId_UsesTheIdentityProviderLookup()
    {
        var result = await Engine().EnrichAsync(Movie(ids: new ExternalIds { Imdb = "tt0133093" }), CancellationToken.None);

        Assert.Equal("movie:tmdb:603", result!.SubjectKey);
        Assert.Equal(100, result.Confidence.Value);
        Assert.Empty(_tmdb.SearchCalls);
    }

    [Fact]
    public async Task Enrich_UnknownTmdbId_FallsBackToOtherIds()
    {
        var result = await Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "999999", Imdb = "tt0133093" }), CancellationToken.None);

        Assert.Equal("movie:tmdb:603", result!.SubjectKey);
    }

    [Fact]
    public async Task Enrich_BySearch_ConfidentMatchIsRecorded()
    {
        var result = await Engine().EnrichAsync(Movie("The Matrix", 1999), CancellationToken.None);

        Assert.Equal(80, result!.Confidence.Value);
        Assert.False(result.IdentifiedById);
        var outcome = Assert.Single(_store.Identifications);
        Assert.True(outcome.Matched);
        Assert.Equal("movie:tmdb:603", outcome.SubjectKey);
    }

    [Fact]
    public async Task Enrich_LowConfidence_ReturnsNothingAndRecordsReview()
    {
        var result = await Engine().EnrichAsync(Movie("The Matrix", 2010) with { Path = "/media/inbox/matrix.mkv" }, CancellationToken.None);

        Assert.Null(result);
        var outcome = Assert.Single(_store.Identifications);
        Assert.False(outcome.Matched);
        Assert.Null(outcome.SubjectKey);
        Assert.Equal("/media/inbox/matrix.mkv", outcome.LookupKey);
        Assert.Equal(25, outcome.Confidence);
        Assert.Equal(["603"], _tmdb.DetailCalls); // only to read its other titles; the match was not used

    }

    [Fact]
    public async Task Enrich_ThresholdIsConfigurable()
    {
        var settings = EnrichmentSettings.Default with { MinimumConfidence = 60 };
        var result = await Engine(settings).EnrichAsync(Movie("The Matrix", 2000), CancellationToken.None);

        Assert.Equal(67, result!.Confidence.Value);
    }

    [Fact]
    public async Task Enrich_SecondaryFailure_KeepsPrimaryData()
    {
        _omdb.Failure = new ProviderUnavailableException("OMDb is unavailable: HTTP 503.");

        var result = await Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        Assert.Equal("The Matrix", result!.Metadata.Values.Title);
        Assert.Equal(8.2f, result.CommunityRating); // fell back to TMDB
        Assert.Null(result.CriticRating);
    }

    [Fact]
    public async Task Enrich_PrimaryFailure_Propagates()
    {
        _tmdb.Failure = new ProviderUnavailableException("TMDB is unavailable: timed out.");

        await Assert.ThrowsAsync<ProviderUnavailableException>(() => Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None));
    }

    [Fact]
    public async Task Enrich_IdentityProviderNotConfigured_ReturnsNothing()
    {
        _tmdb.Configured = false;

        Assert.Null(await Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None));
    }

    [Fact]
    public async Task Enrich_RatingAdapterAlreadyAskedForMetadata_IsNotAskedAgain()
    {
        _omdb.Details.Clear(); // OMDb answers "not found"

        await Engine().EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        Assert.Single(_omdb.DetailCalls);
        Assert.Empty(_omdb.RatingCalls);
    }

    [Fact]
    public async Task Enrich_LimitsCastButKeepsCrew()
    {
        var result = await Engine(EnrichmentSettings.Default with { MaxCastMembers = 5 }).EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        Assert.Equal(5, result!.Metadata.Values.People.Count(p => p.Role == PersonRole.Actor));
        Assert.Contains(result.Metadata.Values.People, p => p.Role == PersonRole.Director);
    }

    [Fact]
    public async Task Enrich_Episode_InheritsTheSeriesIdentity()
    {
        _tmdb.Details["1399"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "Winter Is Coming" };
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, SeasonNumber = 1, EpisodeNumber = 1 };

        var result = await Engine().EnrichAsync(query, CancellationToken.None);

        Assert.Equal("episode:tmdb:1399:1:1", result!.SubjectKey);
        Assert.Equal(100, result.Confidence.Value);
    }

    [Fact]
    public async Task Enrich_EpisodeNamedByDate_IsLookedUpByItsAirDate()
    {
        _tmdb.AiredOn["1399:2021-01-04"] = new EpisodeAddress(2, 1);
        _tmdb.Episodes["1399:2:1"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "January 4, 2021" };
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, AirDate = new DateOnly(2021, 1, 4) };

        var result = await Engine().EnrichAsync(query, CancellationToken.None);

        Assert.Equal("episode:tmdb:1399:2:1", result!.SubjectKey);
        Assert.Equal(new EpisodeAddress(2, 1), result.EpisodeFoundByDate);
        Assert.Equal("January 4, 2021", result.Metadata.Values.Title);
    }

    [Fact]
    public async Task Enrich_EpisodeNamedByDate_WithoutOneEpisodeThatDay_ReturnsNothing()
    {
        _tmdb.Episodes["1399:2:1"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "January 4, 2021" };
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, AirDate = new DateOnly(2021, 1, 5) };

        Assert.Null(await Engine().EnrichAsync(query, CancellationToken.None));
        Assert.Empty(_tmdb.DetailCalls);
    }

    [Fact]
    public async Task Enrich_NumberedEpisode_IgnoresTheAirDate()
    {
        _tmdb.AiredOn["1399:2021-01-04"] = new EpisodeAddress(2, 1);
        _tmdb.Details["1399"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "Winter Is Coming" };
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, SeasonNumber = 1, EpisodeNumber = 1, AirDate = new DateOnly(2021, 1, 4) };

        var result = await Engine().EnrichAsync(query, CancellationToken.None);

        Assert.Equal("episode:tmdb:1399:1:1", result!.SubjectKey);
        Assert.Null(result.EpisodeFoundByDate);
    }

    [Fact]
    public async Task Enrich_SeriesForAnEpisodeNamedByDate_PicksTheSeriesWithAnEpisodeThatDay()
    {
        UseTwoSeriesNamedTheOffice();
        _tmdb.AiredOn["2996:2005-03-24"] = new EpisodeAddress(1, 1);
        var query = OfficeEpisodeFile() with { SeasonNumber = null, EpisodeNumber = null, AirDate = new DateOnly(2005, 3, 24) };

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 }).EnrichAsync(query, CancellationToken.None);

        Assert.Equal("series:tmdb:2996", result!.SubjectKey);
        Assert.Equal(65, result.Confidence.Value);
        var chosen = _store.Identifications.Single().Candidates[0];
        Assert.Contains("episode aired 2005-03-24 exists +10", chosen.Signals);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(1, null)]
    public async Task Enrich_EpisodeWithoutNumbers_ReturnsNothing(int? season, int? episode)
    {
        var query = new MediaQuery { Kind = MediaKind.Episode, SeriesIds = new ExternalIds { Tmdb = "1399" }, SeasonNumber = season, EpisodeNumber = episode };

        Assert.Null(await Engine().EnrichAsync(query, CancellationToken.None));
    }

    [Fact]
    public async Task Enrich_SeriesForAnEpisodeFile_PicksTheSeriesThatHasTheEpisode()
    {
        UseTwoSeriesNamedTheOffice();

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 }).EnrichAsync(OfficeEpisodeFile(), CancellationToken.None);

        Assert.Equal("series:tmdb:2316", result!.SubjectKey);
        Assert.Equal(65, result.Confidence.Value);
    }

    [Fact]
    public async Task Enrich_SeriesWithoutTheEpisodeNumbers_IsNotChecked_AndStaysAmbiguous()
    {
        UseTwoSeriesNamedTheOffice();

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 })
            .EnrichAsync(OfficeEpisodeFile() with { SeasonNumber = null, EpisodeNumber = null }, CancellationToken.None);

        Assert.Null(result);
        Assert.DoesNotContain(MediaKind.Episode, _tmdb.DetailKinds);
    }

    [Fact]
    public async Task Enrich_SeriesThatLacksTheEpisode_NeedsReview()
    {
        _tmdb.Details["1399"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Series, Title = "Game of Thrones" };
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "1399", "Game of Thrones") { Year = 2011 }];
        _tmdb.Episodes["1399:1:1"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "Winter Is Coming" };
        var query = new MediaQuery { Kind = MediaKind.Series, Title = "Game of Thrones", Year = 2011, SeasonNumber = 9, EpisodeNumber = 1 };

        Assert.Null(await Engine().EnrichAsync(query, CancellationToken.None)); // 80 - 25 = 55, below 80
        var outcome = Assert.Single(_store.Identifications);
        Assert.Contains("episode S09E01 missing -25", outcome.Candidates[0].Signals);
    }

    [Fact]
    public async Task Enrich_ChecksTheEpisodeOnTheThreeBestCandidatesOnly()
    {
        _tmdb.Search = Enumerable.Range(1, 5).Select(i => new MatchCandidate(MetadataSource.Tmdb, i.ToString(CultureInfo.InvariantCulture), "Show " + i)).ToList();

        await Engine().EnrichAsync(new MediaQuery { Kind = MediaKind.Series, Title = "Show", SeasonNumber = 1, EpisodeNumber = 1 }, CancellationToken.None);

        Assert.Equal(3, _tmdb.DetailKinds.Count(k => k == MediaKind.Episode));
    }

    [Fact]
    public async Task Enrich_UncertainMovie_TheFileLengthPicksTheCandidateWithTheSameRuntime()
    {
        UseTwoMoviesNamedDune();

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 }).EnrichAsync(DuneFile(), CancellationToken.None);

        Assert.Equal("movie:tmdb:438631", result!.SubjectKey);
        Assert.Equal(65, result.Confidence.Value); // 45 title + 10 kind + 10 runtime; the other one gets -10
        Assert.Equal(["/media/inbox/Dune.mkv"], _lengths.Reads);
    }

    [Fact]
    public async Task Enrich_ConfidentMovie_DoesNotReadTheFileLength()
    {
        await Engine().EnrichAsync(Movie("The Matrix", 1999) with { Path = "/media/inbox/matrix.mkv", CompareRuntime = true }, CancellationToken.None);

        Assert.Empty(_lengths.Reads);
    }

    [Fact]
    public async Task Enrich_WithoutPermissionToCompareRuntime_DoesNotReadTheFileLength()
    {
        UseTwoMoviesNamedDune();

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 }).EnrichAsync(DuneFile() with { CompareRuntime = false }, CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(_lengths.Reads);
    }

    [Fact]
    public async Task Enrich_UnreadableFileLength_LeavesTheMatchUncertain()
    {
        UseTwoMoviesNamedDune();
        _lengths.Length = null;

        var result = await Engine(EnrichmentSettings.Default with { MinimumConfidence = 60 }).EnrichAsync(DuneFile(), CancellationToken.None);

        Assert.Null(result);
        Assert.DoesNotContain(_store.Identifications.Single().Candidates[0].Signals, s => s.StartsWith("runtime", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_ReturnsRankedCandidates()
    {
        var results = await Engine().SearchAsync(Movie("The Matrix", 1999), CancellationToken.None);

        Assert.Equal("603", Assert.Single(results).Candidate.ProviderItemId);
    }

    [Fact]
    public async Task Artwork_NeedsAnId_NeverSearches()
    {
        Assert.Empty(await Engine().GetArtworkAsync(Movie("The Matrix", 1999), CancellationToken.None));
        Assert.Empty(_tmdb.SearchCalls);
    }

    [Fact]
    public async Task Enrich_PrefersTheImdbRatingsFileOverOmdb()
    {
        var file = new FixedRatings(MetadataSource.ImdbDataset, new ProviderRating(RatingSource.Imdb, MetadataSource.ImdbDataset, 8.6, 10) { Votes = 2_100_000 });
        var engine = new MetadataAggregationEngine([_tmdb, _omdb], [_omdb, file], _store, new FixedSettings(EnrichmentSettings.Default), _lengths, new CapturingLogger<MetadataAggregationEngine>());

        var result = await engine.EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        var imdb = Assert.Single(result!.Ratings, r => r.Source == RatingSource.Imdb);
        Assert.Equal(MetadataSource.ImdbDataset, imdb.Provider);
        Assert.Equal(2_100_000, imdb.Votes);
        Assert.Equal(8.6f, result.CommunityRating);
        Assert.Contains(result.Ratings, r => r.Source == RatingSource.RottenTomatoes);
    }

    [Fact]
    public async Task Enrich_AsksATitleMatchedProviderWithTmdbsRecord_NotForMetadata()
    {
        var aniList = new TitleRatings(new ProviderRating(RatingSource.AniList, MetadataSource.AniList, 85, 100) { Votes = 10_000 });
        var engine = new MetadataAggregationEngine([_tmdb, _omdb, aniList], [_omdb, aniList], _store, new FixedSettings(EnrichmentSettings.Default), _lengths, new CapturingLogger<MetadataAggregationEngine>());

        var result = await engine.EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        var asked = Assert.Single(aniList.Asked);
        Assert.Equal(("The Matrix", MetadataSource.Tmdb), (asked.Title, asked.Source));
        Assert.Equal(0, aniList.FindCalls);
        Assert.Contains(result!.Ratings, r => r.Source == RatingSource.AniList && r.Score == 85);
        Assert.Contains(result.Ratings, r => r.Source == RatingSource.Imdb);
    }

    [Fact]
    public async Task Artwork_AddsExtraProvidersAfterTmdb_WithTmdbsIds_AndSurvivesTheirFailure()
    {
        var poster = new ArtworkCandidate(MetadataSource.Tmdb, ArtworkKind.Primary, new Uri("https://image.tmdb.org/t/p/original/poster.jpg"));
        _tmdb.Details["603"] = _tmdb.Details["603"] with { Ids = new ExternalIds { Tmdb = "603", Imdb = "tt0133093" }, Artwork = [poster] };
        var disc = new ArtworkCandidate(MetadataSource.FanartTv, ArtworkKind.Disc, new Uri("https://assets.fanart.tv/fanart/movies/603/moviedisc/disc.png"));
        var fanart = new ExtraArtwork(disc, poster);
        var broken = new ExtraArtwork { Failure = new ProviderUnavailableException("Fanart.tv answered HTTP 500.") };
        var engine = new MetadataAggregationEngine([_tmdb, _omdb, fanart, broken], [_omdb], _store, new FixedSettings(EnrichmentSettings.Default), _lengths, new CapturingLogger<MetadataAggregationEngine>());

        var artwork = await engine.GetArtworkAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);
        var enriched = await engine.EnrichAsync(Movie(ids: new ExternalIds { Tmdb = "603" }), CancellationToken.None);

        Assert.Equal([poster, disc], artwork);
        Assert.Equal(("603", "tt0133093"), (fanart.Asked.Single().Tmdb, fanart.Asked.Single().Imdb));
        Assert.NotNull(enriched);
        Assert.Single(fanart.Asked); // enrichment never asks an image-only provider
    }

    private static MediaQuery DuneFile()
        => new() { Kind = MediaKind.Movie, Title = "Dune", Path = "/media/inbox/Dune.mkv", CompareRuntime = true };

    private void UseTwoMoviesNamedDune()
    {
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "841", "Dune"), new MatchCandidate(MetadataSource.Tmdb, "438631", "Dune")];
        _tmdb.Details["841"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Movie, Title = "Dune", RuntimeMinutes = 90 };
        _tmdb.Details["438631"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Movie, Title = "Dune", RuntimeMinutes = 155 };
        _lengths.Length = TimeSpan.FromMinutes(155.4);
    }

    private static MediaQuery OfficeEpisodeFile()
        => new() { Kind = MediaKind.Series, Title = "The Office", SeasonNumber = 5, EpisodeNumber = 1, Path = "/media/inbox/The.Office.S05E01.mkv" };

    private void UseTwoSeriesNamedTheOffice()
    {
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "2996", "The Office"), new MatchCandidate(MetadataSource.Tmdb, "2316", "The Office")];
        _tmdb.Details["2996"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Series, Title = "The Office", Ids = new ExternalIds { Tmdb = "2996" } };
        _tmdb.Details["2316"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Series, Title = "The Office", Ids = new ExternalIds { Tmdb = "2316" } };
        _tmdb.Episodes["2316:5:1"] = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "Weight Loss" };
    }

    [Fact]
    public async Task Enrich_FileNamedByAnAlternativeTitle_IsRecognized()
    {
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "129", "Spirited Away") { Year = 2001, OriginalTitle = "千と千尋の神隠し" }];
        _tmdb.Details["129"] = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Tmdb = "129" },
            Title = "Spirited Away",
            AlternativeTitles = ["Sen to Chihiro no Kamikakushi", "Chihiro"],
        };

        var result = await Engine().EnrichAsync(Movie("Sen to Chihiro no Kamikakushi", 2001), CancellationToken.None);

        Assert.Equal("129", result!.Metadata.Values.Ids.Tmdb);
        Assert.Equal(80, result.Confidence.Value);
    }

    [Fact]
    public async Task Enrich_AlternativeTitleOfAnotherYear_StaysForReview()
    {
        _tmdb.Search = [new MatchCandidate(MetadataSource.Tmdb, "129", "Spirited Away") { Year = 2001 }];
        _tmdb.Details["129"] = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Tmdb = "129" },
            Title = "Spirited Away",
            AlternativeTitles = ["Sen to Chihiro no Kamikakushi"],
        };

        Assert.Null(await Engine().EnrichAsync(Movie("Sen to Chihiro no Kamikakushi", 2015), CancellationToken.None));
    }

    [Fact]
    public async Task Enrich_ConfidentSearch_ReadsNoOtherTitles()
    {
        await Engine().EnrichAsync(Movie("The Matrix", 1999), CancellationToken.None);

        Assert.Equal(["603"], _tmdb.DetailCalls);
    }

    private static MediaQuery Movie(string? title = null, int? year = null, ExternalIds? ids = null)
        => new() { Kind = MediaKind.Movie, Title = title, Year = year, Ids = ids ?? ExternalIds.Empty };

    private MetadataAggregationEngine Engine(EnrichmentSettings? settings = null)
        => new([_tmdb, _omdb], [_omdb], _store, new FixedSettings(settings ?? EnrichmentSettings.Default), _lengths, new CapturingLogger<MetadataAggregationEngine>());

    private sealed class FakeLengthReader : IMediaLengthReader
    {
        public TimeSpan? Length { get; set; }

        public List<string> Reads { get; } = [];

        public Task<TimeSpan?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            Reads.Add(path);
            return Task.FromResult(Length);
        }
    }

    private sealed class FixedSettings(EnrichmentSettings settings) : IEnrichmentSettingsSource
    {
        public EnrichmentSettings Current => settings;
    }

    private sealed class TitleRatings(params ProviderRating[] ratings) : IMetadataSourceAdapter, ITitleRatingSourceAdapter
    {
        public List<ProviderRecord> Asked { get; } = [];

        public int FindCalls { get; private set; }

        public MetadataSource Source => MetadataSource.AniList;

        public bool IsConfigured => true;

        public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

        public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        {
            FindCalls++;
            return Task.FromResult<string?>(null);
        }

        public Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<ProviderRecord?>(null);

        public Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new ConnectionTestResult(true, "ok"));

        public Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ProviderRating>>([]);

        public Task<IReadOnlyList<ProviderRating>> GetRatingsByTitleAsync(ProviderRecord title, CancellationToken cancellationToken)
        {
            Asked.Add(title);
            return Task.FromResult<IReadOnlyList<ProviderRating>>(ratings);
        }
    }

    private sealed class ExtraArtwork(params ArtworkCandidate[] artwork) : IMetadataSourceAdapter, IArtworkSourceAdapter
    {
        public List<ExternalIds> Asked { get; } = [];

        public ProviderUnavailableException? Failure { get; init; }

        public MetadataSource Source => MetadataSource.FanartTv;

        public bool IsConfigured => true;

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        {
            Asked.Add(ids);
            return Failure is null ? Task.FromResult<IReadOnlyList<ArtworkCandidate>>(artwork) : Task.FromException<IReadOnlyList<ArtworkCandidate>>(Failure);
        }

        public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class FixedRatings(MetadataSource source, params ProviderRating[] ratings) : IRatingSourceAdapter
    {
        public MetadataSource Source => source;

        public bool IsConfigured => true;

        public Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ProviderRating>>(ratings);
    }

    private sealed class FakeAdapter(MetadataSource source) : IMetadataSourceAdapter, IRatingSourceAdapter, IEpisodeDateLookup
    {
        public Dictionary<string, EpisodeAddress> AiredOn { get; } = [];

        public Dictionary<string, ProviderRecord> Details { get; } = [];

        public Dictionary<string, string> Find { get; } = [];

        public IReadOnlyList<MatchCandidate> Search { get; set; } = [];

        public List<string> DetailCalls { get; } = [];

        public Dictionary<string, ProviderRecord> Episodes { get; } = [];

        public List<MediaKind> DetailKinds { get; } = [];

        public List<MediaQuery> SearchCalls { get; } = [];

        public List<ExternalIds> RatingCalls { get; } = [];

        public Exception? Failure { get; set; }

        public bool Configured { get; set; } = true;

        public MetadataSource Source => source;

        public bool IsConfigured => Configured;

        public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        {
            SearchCalls.Add(query);
            return Failure is null ? Task.FromResult(Search) : Task.FromException<IReadOnlyList<MatchCandidate>>(Failure);
        }

        public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        {
            if (source == MetadataSource.Omdb)
            {
                return Task.FromResult(ids.Imdb);
            }

            var id = ids.Imdb is not null && Find.TryGetValue(ids.Imdb, out var found) ? found : null;
            return Task.FromResult(id);
        }

        public Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
        {
            DetailCalls.Add(providerItemId);
            DetailKinds.Add(query.Kind);
            var episodeKey = FormattableString.Invariant($"{providerItemId}:{query.SeasonNumber}:{query.EpisodeNumber}");
            return Failure is null
                ? Task.FromResult(query.Kind == MediaKind.Episode && Episodes.Count > 0 ? Episodes.GetValueOrDefault(episodeKey) : Details.GetValueOrDefault(providerItemId))
                : Task.FromException<ProviderRecord?>(Failure);
        }

        public Task<EpisodeAddress?> FindEpisodeByAirDateAsync(string seriesId, DateOnly airDate, MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult(AiredOn.GetValueOrDefault(FormattableString.Invariant($"{seriesId}:{airDate:yyyy-MM-dd}")));

        public Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new ConnectionTestResult(true, "ok"));

        public Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        {
            RatingCalls.Add(ids);
            return Task.FromResult<IReadOnlyList<ProviderRating>>([]);
        }
    }
}
