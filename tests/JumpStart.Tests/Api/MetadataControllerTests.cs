using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Jellyfin;
using JumpStart.Tests.FileOperations;
using JumpStart.Tests.Providers;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class MetadataControllerTests : IDisposable
{
    private readonly ProviderTestHost _host = new();
    private readonly RecordingArtworkRefresher _artwork = new();
    private readonly MetadataController _controller;

    public MetadataControllerTests()
    {
        _controller = new MetadataController([_host.Tmdb, _host.Omdb, _host.Trakt, _host.FanartTv, _host.Tvdb], _host.Health, new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), null!, _artwork);
    }

    public void Dispose() => _host.Dispose();

    private static Movie CompleteMovie(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Overview = "A story.",
        PremiereDate = new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc),
        Genres = ["Drama"],
        CommunityRating = 7.5f,
        OfficialRating = "R",
        ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "603" },
        ImageInfos =
        [
            new ItemImageInfo { Type = ImageType.Primary, Path = "/images/poster.jpg" },
            new ItemImageInfo { Type = ImageType.Backdrop, Path = "/images/backdrop.jpg" },
            new ItemImageInfo { Type = ImageType.Logo, Path = "/images/logo.png" },
        ],
    };

    private MetadataController WithLibrary(List<InternalItemsQuery> queries, IReadOnlyList<BaseItem> items, IEnrichmentStore? store = null)
    {
        var library = DispatchProxy.Create<ILibraryManager, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        ((JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy)(object)library).Handler = (method, args) =>
        {
            if (method.Name == nameof(ILibraryManager.GetItemList))
            {
                queries.Add((InternalItemsQuery)args[0]!);
                return items;
            }

            if (method.Name == nameof(ILibraryManager.GetItemById) && args.Length == 1 && args[0] is Guid id)
            {
                return items.FirstOrDefault(item => item.Id == id);
            }

            return null;
        };

        return new MetadataController([_host.Tmdb, _host.Omdb, _host.Trakt, _host.FanartTv, _host.Tvdb], _host.Health, store ?? new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), library, _artwork);
    }

    [Fact]
    public void SearchItems_ShortSearch_AsksTheLibraryNothing()
    {
        var queries = new List<InternalItemsQuery>();
        var controller = WithLibrary(queries, []);

        Assert.Empty(controller.SearchItems(" a ").Value!);
        Assert.Empty(controller.SearchItems(null).Value!);
        Assert.Empty(queries);
    }

    [Fact]
    public void SearchItems_ReturnsMatchingItems_WithSeriesNames()
    {
        var queries = new List<InternalItemsQuery>();
        var movie = new Movie { Id = Guid.NewGuid(), Name = "The Matrix", ProductionYear = 1999 };
        var episode = new Episode { Id = Guid.NewGuid(), Name = "Matrix of Lies", SeriesName = "Some Show" };
        var controller = WithLibrary(queries, [movie, episode]);

        var results = controller.SearchItems("  matrix ").Value!;

        var query = Assert.Single(queries);
        Assert.Equal("matrix", query.NameContains);
        Assert.Equal(MetadataController.MaxSearchResults, query.Limit);
        Assert.Equal([BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode], query.IncludeItemTypes);
        Assert.Equal(false, query.IsVirtualItem);
        Assert.Collection(
            results,
            first =>
            {
                Assert.Equal(movie.Id, first.Id);
                Assert.Equal("Movie", first.Kind);
                Assert.Equal(1999, first.Year);
                Assert.Null(first.SeriesName);
            },
            second =>
            {
                Assert.Equal("Episode", second.Kind);
                Assert.Equal("Some Show", second.SeriesName);
            });
    }

    [Fact]
    public void MetadataQuality_ScoresTheLibrary_AndListsTheLeastCompleteFirst()
    {
        var queries = new List<InternalItemsQuery>();
        var complete = CompleteMovie("Alien");
        var noOverview = CompleteMovie("Brazil");
        noOverview.Overview = null;
        var bare = new Movie { Id = Guid.NewGuid(), Name = "Cube" };
        var episode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Pilot",
            SeriesName = "Some Show",
            ParentIndexNumber = 1,
            IndexNumber = 1,
            Overview = "It begins.",
            PremiereDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "349232" },
        };
        var season = new Season { Id = Guid.NewGuid(), Name = "Season 1" };
        var controller = WithLibrary(queries, [complete, noOverview, bare, episode, season]);

        var report = controller.GetMetadataQuality(null, null).Value!;

        var query = Assert.Single(queries);
        Assert.Equal([BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode], query.IncludeItemTypes);
        Assert.Equal(false, query.IsVirtualItem);
        Assert.Equal(4, report.Total);
        Assert.Equal(1, report.Complete);
        Assert.Equal(3, report.Incomplete);
        Assert.Equal(68.8, report.Average);
        Assert.Equal(2, report.MissingArtwork);
        Assert.Collection(
            report.Items,
            first =>
            {
                Assert.Equal(bare.Id, first.Id);
                Assert.Equal(10, first.Score);
                Assert.Equal(QualityCheck.Overview, first.Missing[0]);
                Assert.DoesNotContain(QualityCheck.Title, first.Missing);
            },
            second =>
            {
                Assert.Equal("Episode", second.Kind);
                Assert.Equal(80, second.Score);
                Assert.Equal([QualityCheck.PrimaryImage], second.Missing);
                Assert.Equal("Some Show", second.SeriesName);
                Assert.Equal(1, second.SeasonNumber);
                Assert.Equal(1, second.EpisodeNumber);
            },
            third =>
            {
                Assert.Equal(noOverview.Id, third.Id);
                Assert.Equal(85, third.Score);
                Assert.Equal([QualityCheck.Overview], third.Missing);
                Assert.Null(third.SeasonNumber);
            });
    }

    [Fact]
    public void MetadataQuality_FiltersByKind_AndHonoursTheLimit()
    {
        var queries = new List<InternalItemsQuery>();
        var controller = WithLibrary(queries, [new Movie { Id = Guid.NewGuid(), Name = "A" }, new Movie { Id = Guid.NewGuid(), Name = "B" }]);

        var report = controller.GetMetadataQuality(" series ", 1).Value!;

        Assert.Equal([BaseItemKind.Series], Assert.Single(queries).IncludeItemTypes);
        Assert.Equal(2, report.Total);
        Assert.Single(report.Items);
    }

    [Theory]
    [InlineData("Season")]
    [InlineData("Music")]
    [InlineData("2")]
    public void MetadataQuality_UnknownKind_IsBadRequest_AndAsksTheLibraryNothing(string kind)
    {
        var queries = new List<InternalItemsQuery>();
        var controller = WithLibrary(queries, []);

        Assert.IsType<BadRequestObjectResult>(controller.GetMetadataQuality(kind, null).Result);
        Assert.Empty(queries);
    }

    [Fact]
    public void MetadataQuality_EmptyLibrary_HasNoAverage()
    {
        var report = WithLibrary([], []).GetMetadataQuality(null, 0).Value!;

        Assert.Equal(0, report.Total);
        Assert.Null(report.Average);
        Assert.Empty(report.Items);
    }

    [Fact]
    public void FillMissingArtwork_WithoutApproval_IsConflict_AndQueuesNothing()
    {
        var queries = new List<InternalItemsQuery>();
        var controller = WithLibrary(queries, [new Movie { Id = Guid.NewGuid(), Name = "Cube" }]);

        Assert.IsType<ConflictObjectResult>(controller.FillMissingArtwork(null, approved: false).Result);
        Assert.Empty(queries);
        Assert.Empty(_artwork.Queued);
    }

    [Fact]
    public void FillMissingArtwork_QueuesOnlyItemsThatLackImages_LeastCompleteFirst()
    {
        var complete = CompleteMovie("Alien");
        var noOverview = CompleteMovie("Brazil");
        noOverview.Overview = null;
        var noLogo = CompleteMovie("Heat");
        noLogo.ImageInfos = [.. noLogo.ImageInfos.Where(i => i.Type != ImageType.Logo)];
        var bare = new Movie { Id = Guid.NewGuid(), Name = "Cube" };
        var controller = WithLibrary([], [complete, noOverview, noLogo, bare]);

        var result = controller.FillMissingArtwork(" movie ", approved: true).Value!;

        Assert.Equal(2, result.Queued);
        Assert.Equal(0, result.Remaining);
        Assert.Equal([bare.Id, noLogo.Id], _artwork.Queued);
    }

    [Fact]
    public void FillMissingArtwork_QueuesAtMostTheCap_AndReportsTheRest()
    {
        var items = Enumerable.Range(0, MetadataController.MaxArtworkItems + 3)
            .Select(i => (BaseItem)new Movie { Id = Guid.NewGuid(), Name = $"Movie {i:D3}" })
            .ToList();
        var controller = WithLibrary([], items);

        var result = controller.FillMissingArtwork(null, approved: true).Value!;

        Assert.Equal(MetadataController.MaxArtworkItems, result.Queued);
        Assert.Equal(3, result.Remaining);
        Assert.Equal(MetadataController.MaxArtworkItems, _artwork.Queued.Count);
        Assert.Equal(items[0].Id, _artwork.Queued[0]);
    }

    [Fact]
    public void FillMissingArtwork_UnknownKind_IsBadRequest_EvenWhenApproved()
    {
        var queries = new List<InternalItemsQuery>();

        Assert.IsType<BadRequestObjectResult>(WithLibrary(queries, []).FillMissingArtwork("Season", approved: true).Result);
        Assert.Empty(queries);
        Assert.Empty(_artwork.Queued);
    }

    [Fact]
    public void Controller_RequiresAdministrator()
    {
        var authorize = typeof(MetadataController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, authorize.Policy);
    }

    [Fact]
    public async Task Providers_ReportConfigurationAndHealth_WithoutSecrets()
    {
        _host.Handler.On("/3/configuration", HttpStatusCode.OK, "{}");
        await _host.Tmdb.TestConnectionAsync(CancellationToken.None);
        _host.Configuration.Current.EnableOmdb = false;

        var providers = _controller.GetProviders().Value!;
        var json = JsonSerializer.Serialize(providers);

        Assert.True(providers.Single(p => p.Source == MetadataSource.Tmdb).Configured);
        Assert.NotNull(providers.Single(p => p.Source == MetadataSource.Tmdb).LastSuccess);
        Assert.False(providers.Single(p => p.Source == MetadataSource.Omdb).Configured);
        Assert.True(providers.Single(p => p.Source == MetadataSource.Trakt).Configured);
        Assert.True(providers.Single(p => p.Source == MetadataSource.FanartTv).Configured);
        Assert.True(providers.Single(p => p.Source == MetadataSource.Tvdb).Configured);
        Assert.DoesNotContain(ProviderTestHost.TmdbKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.OmdbKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.TraktKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.FanartKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.TvdbKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.TvdbPin, json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Nope")]
    [InlineData("1")]
    [InlineData("AniList")]
    public async Task Test_UnknownProvider_IsNotFound(string source)
    {
        Assert.IsType<NotFoundResult>((await _controller.TestProvider(source, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task Test_ReturnsTheAdapterResult()
    {
        _host.Handler.On("/3/configuration", HttpStatusCode.Unauthorized, "{}");

        var result = (await _controller.TestProvider("tmdb", CancellationToken.None)).Value!;

        Assert.False(result.Success);
        Assert.Contains("401", result.Message, StringComparison.Ordinal);
    }

    private sealed class RecordingArtworkRefresher : IMissingArtworkRefresher
    {
        public List<Guid> Queued { get; } = [];

        public void QueueMissingImages(Guid itemId) => Queued.Add(itemId);
    }

    [Fact]
    public async Task ItemRatings_NamesTheFieldsJellyfinKeepsLocked()
    {
        var movie = CompleteMovie("The Matrix");
        movie.LockedFields = [MetadataField.Name, MetadataField.Cast, MetadataField.Overview, MetadataField.Name];
        var store = new InMemoryEnrichmentStore();
        var subject = SubjectKeys.ForItem(movie)!;
        await store.SaveEnrichmentAsync(
            subject,
            [],
            [new FieldProvenance(MetadataFieldKey.Title, MetadataSource.Tmdb, "h1"), new FieldProvenance(MetadataFieldKey.Genres, MetadataSource.Tmdb, "h2")],
            TestContext.Current.CancellationToken);
        var controller = WithLibrary([], [movie], store);

        var result = (await controller.GetItemRatings(movie.Id, TestContext.Current.CancellationToken)).Value!;

        Assert.False(result.ItemLocked);
        Assert.Equal([MetadataFieldKey.Title, MetadataFieldKey.Overview, MetadataFieldKey.People], result.LockedFields);
        Assert.Equal(2, result.Provenance.Count);
    }

    [Fact]
    public async Task ItemRatings_LockedItem_KeepsEveryField()
    {
        var movie = CompleteMovie("The Matrix");
        movie.IsLocked = true;
        var store = new InMemoryEnrichmentStore();
        await store.SaveEnrichmentAsync(SubjectKeys.ForItem(movie)!, [], [], TestContext.Current.CancellationToken);
        var controller = WithLibrary([], [movie], store);

        var result = (await controller.GetItemRatings(movie.Id, TestContext.Current.CancellationToken)).Value!;

        Assert.True(result.ItemLocked);
        Assert.Equal(Enum.GetValues<MetadataFieldKey>(), result.LockedFields);
    }

    [Fact]
    public async Task ItemRatings_NoLocks_ListsNone()
    {
        var movie = CompleteMovie("The Matrix");
        var store = new InMemoryEnrichmentStore();
        await store.SaveEnrichmentAsync(SubjectKeys.ForItem(movie)!, [], [], TestContext.Current.CancellationToken);
        var controller = WithLibrary([], [movie], store);

        var result = (await controller.GetItemRatings(movie.Id, TestContext.Current.CancellationToken)).Value!;

        Assert.False(result.ItemLocked);
        Assert.Empty(result.LockedFields);
    }
}
