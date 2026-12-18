using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Jellyfin;
using JumpStart.Providers.Http;
using JumpStart.Ratings;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static JumpStart.Tests.FileOperations.JellyfinFileLibrarySynchronizerTests;

namespace JumpStart.Tests.Jellyfin;

public class PreserveExistingMetadataTests
{
    private static readonly DateTime _refreshed = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void Applies_OnlyToAnAutomaticRefreshOfAnItemRefreshedBefore(bool preserve, bool automated, bool refreshedBefore, bool expected)
    {
        var existing = new Movie { DateLastRefreshed = refreshedBefore ? _refreshed : default };

        Assert.Equal(expected, ExistingMetadataKeeper.Applies(preserve, automated, existing));
    }

    [Fact]
    public void Applies_NotWithoutAnExistingItem()
        => Assert.False(ExistingMetadataKeeper.Applies(preserveExisting: true, isAutomated: true, existing: null));

    [Fact]
    public void KeepFilledFields_KeepsFilledValues_FillsEmptyOnes_AndLeavesRatings()
    {
        var existing = new Movie
        {
            Name = "My Title",
            Overview = "My own summary.",
            PremiereDate = new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            Genres = ["Drama"],
            CollectionName = "My Collection",
            CommunityRating = 5f,
        };
        var result = Result(new Movie
        {
            Name = "The Matrix",
            Overview = "A hacker learns the truth.",
            Tagline = "Welcome to the Real World.",
            PremiereDate = new DateTime(1999, 3, 30, 0, 0, 0, DateTimeKind.Utc),
            Genres = ["Action", "Science Fiction"],
            CollectionName = "The Matrix Collection",
            CommunityRating = 8.7f,
            CriticRating = 83f,
        });

        ExistingMetadataKeeper.KeepFilledFields(result, existing, existingHasPeople: false);

        var movie = (Movie)result.Item;
        Assert.Equal(("My Title", "My own summary."), (movie.Name, movie.Overview));
        Assert.Equal(new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc), movie.PremiereDate);
        Assert.Equal(["Drama"], movie.Genres);
        Assert.Equal("My Collection", movie.CollectionName);
        Assert.Equal("Welcome to the Real World.", movie.Tagline);
        Assert.Equal((8.7f, 83f), (movie.CommunityRating, movie.CriticRating));
    }

    [Fact]
    public void KeepFilledFields_KeepsSeriesStatus_OnlyWhenTheItemHasOne()
    {
        var kept = Result(new Series { Status = SeriesStatus.Ended });
        ExistingMetadataKeeper.KeepFilledFields(kept, new Series { Status = SeriesStatus.Continuing }, existingHasPeople: false);

        var filled = Result(new Series { Status = SeriesStatus.Ended });
        ExistingMetadataKeeper.KeepFilledFields(filled, new Series(), existingHasPeople: false);

        Assert.Equal(SeriesStatus.Continuing, ((Series)kept.Item).Status);
        Assert.Equal(SeriesStatus.Ended, ((Series)filled.Item).Status);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void KeepFilledFields_DropsJumpStartsPeople_WhenTheItemHasPeople(bool existingHasPeople, int expected)
    {
        var result = Result(new Movie());
        result.AddPerson(new PersonInfo { Name = "Keanu Reeves" });

        ExistingMetadataKeeper.KeepFilledFields(result, new Movie(), existingHasPeople);

        Assert.Equal(expected, result.People.Count);
    }

    [Theory]
    [InlineData(true, true, "My Title")]
    [InlineData(false, true, "The Matrix")]
    [InlineData(true, false, "The Matrix")]
    public async Task Provider_KeepsTheTitle_OnlyForAnAutomaticRefreshWithTheSettingOn(bool preserve, bool automated, string expected)
    {
        const string path = "/media/movies/The Matrix (1999)/The Matrix.mkv";
        var existing = new Movie { Path = path, Name = "My Title", DateLastRefreshed = _refreshed };
        var library = DispatchProxy.Create<ILibraryManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)library).Handler = (method, args) => method.Name switch
        {
            nameof(ILibraryManager.FindByPath) => (string)args[0]! == path ? existing : null,
            nameof(ILibraryManager.GetPeople) => new List<PersonInfo>(),
            _ => null,
        };
        var provider = new JumpStartMovieProvider(
            new FakeEnricher(),
            new ArtworkDownloader(new NoHttpClientFactory()),
            library,
            new FakeConfiguration(new PluginConfiguration { PreserveExistingMetadata = preserve }),
            NullLogger<JumpStartMovieProvider>.Instance);

        var result = await provider.GetMetadata(new MovieInfo { Name = "The Matrix", Path = path, IsAutomated = automated }, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Item.Name);
        Assert.Equal(8.7f, result.Item.CommunityRating);
    }

    private static MetadataResult<T> Result<T>(T item)
        where T : BaseItem
        => new() { Item = item, HasMetadata = true };

    private sealed class FakeEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<EnrichmentResult?>(new EnrichmentResult
            {
                SubjectKey = "movie:tmdb:603",
                Confidence = new ConfidenceScore(100),
                IdentifiedById = true,
                Metadata = new MergedMetadata(new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Movie, Ids = new ExternalIds { Tmdb = "603" }, Title = "The Matrix" }, []),
                Ratings = [],
                UnifiedScore = new UnifiedScoreResult(null, [], 0),
                CommunityRating = 8.7f,
            });

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ScoredCandidate>>([]);

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ArtworkCandidate>>([]);
    }

    private sealed class FakeConfiguration(PluginConfiguration current) : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current { get; } = current;
    }

    private sealed class NoHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("No HTTP in tests.");
    }
}
