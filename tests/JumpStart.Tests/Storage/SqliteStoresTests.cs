using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Storage;

public sealed class SqliteStoresTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeConfigurationAccessor _configuration = new();
    private readonly JumpStartDatabase _database;

    public SqliteStoresTests()
    {
        _database = new JumpStartDatabase(_temp.Combine("jumpstart.db"), SchemaMigrations.All, new CapturingLogger<JumpStartDatabase>(), _clock);
    }

    public void Dispose()
    {
        _database.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Migrations_CreateTheMetadataTables()
    {
        await _database.InitializeAsync(CancellationToken.None);

        Assert.Equal(SchemaMigrations.All[^1].Version, _database.SchemaVersion);
    }

    [Fact]
    public async Task Cache_RoundTripsAndExpires()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var cache = Cache();

        await cache.SetAsync(MetadataSource.Tmdb, "movie/603", "{\"id\":603}", TimeSpan.FromHours(1), CancellationToken.None);

        Assert.Equal("{\"id\":603}", await cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
        Assert.Null(await cache.GetAsync(MetadataSource.Omdb, "movie/603", CancellationToken.None));

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Null(await cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
    }

    [Fact]
    public async Task Cache_EvictsLeastRecentlyUsedBeyondTheCap()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.CacheSizeLimitMegabytes = 10;
        var cache = Cache();
        var big = new string('x', 2 * 1024 * 1024); // 4 MB as UTF-16

        await cache.SetAsync(MetadataSource.Tmdb, "a", big, TimeSpan.FromDays(1), CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await cache.SetAsync(MetadataSource.Tmdb, "b", big, TimeSpan.FromDays(1), CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.NotNull(await cache.GetAsync(MetadataSource.Tmdb, "a", CancellationToken.None)); // "a" is now the most recent
        _clock.Advance(TimeSpan.FromSeconds(1));
        await cache.SetAsync(MetadataSource.Tmdb, "c", big, TimeSpan.FromDays(1), CancellationToken.None);

        await cache.EvictAsync(CancellationToken.None);

        Assert.Null(await cache.GetAsync(MetadataSource.Tmdb, "b", CancellationToken.None));
        Assert.NotNull(await cache.GetAsync(MetadataSource.Tmdb, "a", CancellationToken.None));
        Assert.NotNull(await cache.GetAsync(MetadataSource.Tmdb, "c", CancellationToken.None));
    }

    [Fact]
    public async Task Cache_RemovesOneProviderOnly()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var cache = Cache();
        await cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb", TimeSpan.FromHours(1), CancellationToken.None);
        await cache.SetAsync(MetadataSource.Omdb, "?i=tt0133093", "omdb", TimeSpan.FromHours(1), CancellationToken.None);

        await cache.RemoveProviderAsync(MetadataSource.Tmdb, CancellationToken.None);

        Assert.Null(await cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
        Assert.Equal("omdb", await cache.GetAsync(MetadataSource.Omdb, "?i=tt0133093", CancellationToken.None));
    }

    [Fact]
    public async Task Cache_ReportsUsagePerProvider_AndClearsOnlyTheCache()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var cache = Cache();
        var store = Store();
        await cache.SetAsync(MetadataSource.Tmdb, "movie/603", "tmdb-a", TimeSpan.FromHours(1), CancellationToken.None);
        await cache.SetAsync(MetadataSource.Tmdb, "movie/604", "tmdb-b", TimeSpan.FromHours(1), CancellationToken.None);
        await cache.SetAsync(MetadataSource.Omdb, "?i=tt0133093", "omdb", TimeSpan.FromHours(1), CancellationToken.None);
        await store.SaveEnrichmentAsync("movie:tmdb:603", [new ProviderRating(RatingSource.Imdb, MetadataSource.Omdb, 8.7, 10)], [], CancellationToken.None);

        var usage = await cache.GetUsageAsync(CancellationToken.None);
        Assert.Equal(["Omdb", "Tmdb"], usage.Select(u => u.Provider));
        Assert.Equal(1, usage[0].Entries);
        Assert.Equal(2, usage[1].Entries);
        Assert.All(usage, u => Assert.True(u.Bytes > 0));

        Assert.Equal(3, await cache.ClearAsync(CancellationToken.None));
        Assert.Empty(await cache.GetUsageAsync(CancellationToken.None));
        Assert.Null(await cache.GetAsync(MetadataSource.Tmdb, "movie/603", CancellationToken.None));
        Assert.NotNull(await store.GetEnrichmentAsync("movie:tmdb:603", CancellationToken.None));
    }

    [Fact]
    public async Task Stores_BeforeInitialization_AreHarmlessMisses()
    {
        var cache = Cache();
        var store = Store();

        await cache.SetAsync(MetadataSource.Tmdb, "k", "v", TimeSpan.FromHours(1), CancellationToken.None);
        Assert.Null(await cache.GetAsync(MetadataSource.Tmdb, "k", CancellationToken.None));
        await cache.RemoveProviderAsync(MetadataSource.Tmdb, CancellationToken.None);
        Assert.Empty(await cache.GetUsageAsync(CancellationToken.None));
        Assert.Null(await cache.ClearAsync(CancellationToken.None));
        await store.SaveEnrichmentAsync("movie:tmdb:1", [], [], CancellationToken.None);
        Assert.Null(await store.GetEnrichmentAsync("movie:tmdb:1", CancellationToken.None));
    }

    [Fact]
    public async Task Enrichment_RoundTripsAndReplaces()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();
        ProviderRating[] ratings =
        [
            new(RatingSource.Imdb, MetadataSource.Omdb, 8.7, 10) { Votes = 2_000_000, Url = new Uri("https://www.imdb.com/title/tt0133093/") },
            new(RatingSource.RottenTomatoes, MetadataSource.Omdb, 83, 100),
        ];
        FieldProvenance[] provenance = [new(MetadataFieldKey.Title, MetadataSource.Tmdb, "AB12")];

        await store.SaveEnrichmentAsync("movie:tmdb:603", ratings, provenance, CancellationToken.None);
        await store.SaveEnrichmentAsync("movie:tmdb:603", [ratings[0]], provenance, CancellationToken.None);
        var stored = await store.GetEnrichmentAsync("movie:tmdb:603", CancellationToken.None);

        var rating = Assert.Single(stored!.Ratings);
        Assert.Equal(ratings[0], rating);
        Assert.Equal(provenance, stored.Provenance);
        Assert.Equal(_clock.GetUtcNow(), stored.UpdatedAt);
        Assert.Null(await store.GetEnrichmentAsync("movie:tmdb:604", CancellationToken.None));
    }

    [Fact]
    public async Task Identification_IsUpsertedByLookupKey()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();
        var outcome = new IdentificationOutcome { LookupKey = "/media/a.mkv", Kind = MediaKind.Movie, QueryTitle = "A", Matched = false, Confidence = 40 };

        await store.SaveIdentificationAsync(outcome, CancellationToken.None);
        await store.SaveIdentificationAsync(outcome with { Matched = true, Confidence = 90, SubjectKey = "movie:tmdb:1" }, CancellationToken.None);

        var connection = await _database.OpenConnectionAsync(CancellationToken.None);
        await using (connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*), MAX(matched), MAX(confidence) FROM identifications;";
            using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
            Assert.True(await reader.ReadAsync(CancellationToken.None));
            Assert.Equal((1L, 1L, 90L), (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
        }
    }

    private SqliteProviderCache Cache() => new(_database, _configuration, _clock, new CapturingLogger<SqliteProviderCache>());

    private SqliteEnrichmentStore Store() => new(_database, _clock, new CapturingLogger<SqliteEnrichmentStore>());

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
