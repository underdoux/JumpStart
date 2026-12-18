using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Core.Enums;
using JumpStart.Health;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class MaintenanceControllerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly PluginHealth _health = new();
    private readonly FakeConfigurationAccessor _configuration = new();
    private readonly JumpStartPaths _paths;
    private readonly JumpStartDatabase _database;
    private readonly SqliteProviderCache _cache;
    private readonly MaintenanceController _controller;

    public MaintenanceControllerTests()
    {
        _paths = new JumpStartPaths(_temp.Combine("data"));
        _database = new JumpStartDatabase(_paths.DatabasePath, SchemaMigrations.All, NullLogger<JumpStartDatabase>.Instance, TimeProvider.System);
        _cache = new SqliteProviderCache(_database, _configuration, TimeProvider.System, NullLogger<SqliteProviderCache>.Instance);
        _controller = new MaintenanceController(_health, _database, _paths, _cache, _configuration);
    }

    public void Dispose()
    {
        _database.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Controller_RequiresAdministratorPolicy()
    {
        var attribute = Assert.Single(typeof(MaintenanceController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, ((AuthorizeAttribute)attribute).Policy);
    }

    [Fact]
    public async Task Get_ReportsDatabaseAndCacheUse()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _health.ReportDatabaseReady();
        _configuration.Current.CacheSizeLimitMegabytes = 250;
        await _cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb", TimeSpan.FromHours(1), CancellationToken.None);
        await _cache.SetAsync(MetadataSource.Omdb, "?i=tt0133093", "omdb", TimeSpan.FromHours(1), CancellationToken.None);

        var response = Assert.IsType<MaintenanceResponse>((await _controller.GetMaintenance(CancellationToken.None)).Value);

        Assert.Equal(DatabaseState.Ready, response.DatabaseState);
        Assert.Equal(_database.SchemaVersion, response.SchemaVersion);
        Assert.True(response.DatabaseBytes > 0);
        Assert.Equal(250, response.CacheLimitMegabytes);
        Assert.Equal(2, response.CacheEntries);
        Assert.Equal(2, response.Providers.Count);
    }

    [Fact]
    public async Task Clear_WithoutApproval_IsRefused_AndKeepsTheCache()
    {
        await _database.InitializeAsync(CancellationToken.None);
        await _cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb", TimeSpan.FromHours(1), CancellationToken.None);

        var result = await _controller.ClearProviderCache(approved: false, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("tmdb", await _cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
    }

    [Fact]
    public async Task Clear_WithApproval_RemovesEveryCachedResponse()
    {
        await _database.InitializeAsync(CancellationToken.None);
        await _cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb", TimeSpan.FromHours(1), CancellationToken.None);
        await _cache.SetAsync(MetadataSource.Omdb, "?i=tt0133093", "omdb", TimeSpan.FromHours(1), CancellationToken.None);

        var result = await _controller.ClearProviderCache(approved: true, CancellationToken.None);

        Assert.Equal(2, Assert.IsType<CacheClearResponse>(result.Value).RemovedEntries);
        Assert.Null(await _cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
    }

    [Fact]
    public async Task Clear_WhenTheDatabaseIsUnavailable_Returns503()
    {
        var result = await _controller.ClearProviderCache(approved: true, CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status.StatusCode);
    }
}
