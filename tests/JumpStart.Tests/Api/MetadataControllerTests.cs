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
using JumpStart.Tests.FileOperations;
using JumpStart.Tests.Providers;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class MetadataControllerTests : IDisposable
{
    private readonly ProviderTestHost _host = new();
    private readonly MetadataController _controller;

    public MetadataControllerTests()
    {
        _controller = new MetadataController([_host.Tmdb, _host.Omdb, _host.Trakt, _host.FanartTv, _host.Tvdb], _host.Health, new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), null!);
    }

    public void Dispose() => _host.Dispose();

    private MetadataController WithLibrary(List<InternalItemsQuery> queries, IReadOnlyList<BaseItem> items)
    {
        var library = DispatchProxy.Create<ILibraryManager, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        ((JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy)(object)library).Handler = (method, args) =>
        {
            if (method.Name == nameof(ILibraryManager.GetItemList))
            {
                queries.Add((InternalItemsQuery)args[0]!);
                return items;
            }

            return null;
        };

        return new MetadataController([_host.Tmdb, _host.Omdb, _host.Trakt, _host.FanartTv, _host.Tvdb], _host.Health, new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), library);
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
}
