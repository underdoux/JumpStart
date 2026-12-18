using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.BackgroundJobs;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class ProviderCachePurgeServiceTests
{
    private readonly InMemoryProviderCache _cache = new();
    private readonly FakeConfigurationAccessor _configuration = new();

    [Fact]
    public async Task TurnedOffProvider_LosesItsCachedResponses_OthersKeepTheirs()
    {
        await Fill();
        _configuration.Current.EnableTmdb = false;

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(["Omdb|?i=tt0133093"], _cache.Entries.Keys);
    }

    [Fact]
    public async Task ProvidersThatAreOn_KeepTheirCachedResponses()
    {
        await Fill();

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(2, _cache.Entries.Count);
    }

    [Fact]
    public async Task ServerStart_PurgesTurnedOffProviders()
    {
        await Fill();
        _configuration.Current.EnableOmdb = false;
        var service = Service();

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(["Tmdb|movie/603"], _cache.Entries.Keys);
    }

    [Fact]
    public async Task TurningTvdbOff_PurgesOnlyTvdb()
    {
        await Fill();
        await _cache.SetAsync(MetadataSource.Tvdb, "v4/series/81189/extended?meta=translations&short=true", "tvdb", TimeSpan.FromHours(24), CancellationToken.None);
        _configuration.Current.EnableTvdb = false;
        _configuration.Current.EnableAniList = true;

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(2, _cache.Entries.Count);
        Assert.DoesNotContain(_cache.Entries.Keys, k => k.StartsWith("Tvdb|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TurningFanartTvOff_PurgesOnlyFanartTv()
    {
        await Fill();
        await _cache.SetAsync(MetadataSource.FanartTv, "v3/movies/603", "fanart", TimeSpan.FromDays(3), CancellationToken.None);
        _configuration.Current.EnableFanartTv = false;
        _configuration.Current.EnableAniList = true;

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(2, _cache.Entries.Count);
        Assert.DoesNotContain(_cache.Entries.Keys, k => k.StartsWith("FanartTv|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TurningTraktOff_PurgesOnlyTrakt()
    {
        await Fill();
        await _cache.SetAsync(MetadataSource.Trakt, "movies/tt0133093?extended=full", "trakt", TimeSpan.FromHours(1), CancellationToken.None);
        _configuration.Current.EnableTrakt = false;
        _configuration.Current.EnableAniList = true;

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(2, _cache.Entries.Count);
        Assert.DoesNotContain(_cache.Entries.Keys, k => k.StartsWith("Trakt|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AniListIsOffByDefault_SoItsCacheIsPurged()
    {
        await Fill();
        await _cache.SetAsync(MetadataSource.AniList, "#abc", "anilist", TimeSpan.FromHours(1), CancellationToken.None);

        await Service().PurgeDisabledProvidersAsync(CancellationToken.None);

        Assert.Equal(2, _cache.Entries.Count);
        Assert.DoesNotContain(_cache.Entries.Keys, k => k.StartsWith("AniList|", StringComparison.Ordinal));
    }

    private ProviderCachePurgeService Service() => new(_cache, _configuration, new CapturingLogger<ProviderCachePurgeService>());

    private async Task Fill()
    {
        await _cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb", TimeSpan.FromHours(1), CancellationToken.None);
        await _cache.SetAsync(MetadataSource.Omdb, "?i=tt0133093", "omdb", TimeSpan.FromHours(1), CancellationToken.None);
    }
}
