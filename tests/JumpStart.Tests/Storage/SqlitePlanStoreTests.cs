using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Xunit;

namespace JumpStart.Tests.Storage;

public sealed class SqlitePlanStoreTests : IDisposable
{
    private static readonly DateTimeOffset _start = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private readonly TempDirectory _temp = new();
    private readonly FakeTime _clock = new() { Now = _start };
    private readonly JumpStartDatabase _database;

    public SqlitePlanStoreTests()
    {
        _database = new JumpStartDatabase(_temp.Combine("jumpstart.db"), SchemaMigrations.All, new CapturingLogger<JumpStartDatabase>(), _clock);
    }

    public void Dispose()
    {
        _database.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Plan_RoundTripsWithEveryDetail()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();
        var plan = Plan(_start);

        await store.SavePlanAsync(plan, PlanRegistry.MaxPlans, CancellationToken.None);
        var loaded = Assert.Single(await store.LoadPlansAsync(PlanRegistry.MaxPlans, CancellationToken.None));

        Assert.Equal(SqlitePlanStore.Serialize(plan), SqlitePlanStore.Serialize(loaded));
        var item = Assert.Single(loaded.Items);
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Equal(OrganizerRootKind.Movies, item.DestinationRootKind);
        var step = Assert.Single(item.Steps);
        Assert.Equal(1234, step.ExpectedSourceSize);
        Assert.Equal(5678, step.ExpectedSourceLastWriteTicks);
        Assert.Equal("/movies/Heat (1995)/Heat (1995) [1].mkv", Assert.Single(item.Collisions).SuggestedPath);
        Assert.Equal(ScanSkipReason.TrickplayFolder, Assert.Single(loaded.Skipped).Reason);
    }

    [Fact]
    public async Task Save_KeepsOnlyTheNewestPlans()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();
        var plans = Enumerable.Range(0, 5).Select(i => Plan(_start.AddMinutes(i))).ToList();

        foreach (var plan in plans)
        {
            await store.SavePlanAsync(plan, 3, CancellationToken.None);
        }

        var loaded = await store.LoadPlansAsync(10, CancellationToken.None);
        Assert.Equal(plans.Skip(2).Reverse().Select(p => p.Id), loaded.Select(p => p.Id));
    }

    [Fact]
    public async Task UnreadablePlan_IsDroppedAndTheRestLoad()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();
        var good = Plan(_start);
        await store.SavePlanAsync(good, PlanRegistry.MaxPlans, CancellationToken.None);
        await ExecuteAsync("INSERT INTO organization_plans (id, created_at, plan_json) VALUES ('bad', 1, '{\"Id\":42}');");

        var loaded = await store.LoadPlansAsync(PlanRegistry.MaxPlans, CancellationToken.None);

        Assert.Equal(good.Id, Assert.Single(loaded).Id);
        Assert.Equal(1L, await ScalarAsync("SELECT COUNT(*) FROM organization_plans;"));
    }

    [Fact]
    public async Task ReviewState_RoundTripsAndIsReplaced()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var store = Store();

        Assert.Null(await store.GetReviewStateAsync("inbox", CancellationToken.None));
        await store.SaveReviewStateAsync("inbox", "{\"a\":1}", CancellationToken.None);
        await store.SaveReviewStateAsync("inbox", "{\"a\":2}", CancellationToken.None);

        Assert.Equal("{\"a\":2}", await store.GetReviewStateAsync("inbox", CancellationToken.None));
        Assert.Null(await store.GetReviewStateAsync("library", CancellationToken.None));
    }

    [Fact]
    public async Task BeforeTheDatabaseIsReady_NothingIsKeptAndNothingFails()
    {
        var store = Store();

        Assert.False(store.IsAvailable);
        await store.SavePlanAsync(Plan(_start), PlanRegistry.MaxPlans, CancellationToken.None);
        await store.SaveReviewStateAsync("inbox", "{}", CancellationToken.None);
        Assert.Empty(await store.LoadPlansAsync(PlanRegistry.MaxPlans, CancellationToken.None));
        Assert.Null(await store.GetReviewStateAsync("inbox", CancellationToken.None));
    }

    [Fact]
    public async Task Registry_FindsItsPlansAgainAfterARestart()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var plan = Plan(_start);
        await new PlanRegistry(Store()).StoreAsync(plan, CancellationToken.None);

        var afterRestart = new PlanRegistry(Store());
        var restored = await afterRestart.GetAsync(plan.Id, CancellationToken.None);

        Assert.NotNull(restored);
        Assert.Equal(SqlitePlanStore.Serialize(plan), SqlitePlanStore.Serialize(restored));
    }

    [Fact]
    public async Task Registry_RemovedItemStaysRemovedAfterARestart()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var registry = new PlanRegistry(Store());
        var plan = Plan(_start);
        await registry.StoreAsync(plan, CancellationToken.None);

        Assert.True(await registry.RemoveItemAsync(plan.Id, plan.Items[0].SourcePath, CancellationToken.None));
        Assert.False(await registry.RemoveItemAsync(plan.Id, plan.Items[0].SourcePath, CancellationToken.None));
        Assert.False(await registry.RemoveItemAsync(Guid.NewGuid(), plan.Items[0].SourcePath, CancellationToken.None));

        var restored = await new PlanRegistry(Store()).GetAsync(plan.Id, CancellationToken.None);
        Assert.NotNull(restored);
        Assert.Empty(restored.Items);
        Assert.Equal(plan.Skipped.Count, restored.Skipped.Count);
    }

    [Fact]
    public async Task Registry_KeepsAtMostItsCapInTheDatabase()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var registry = new PlanRegistry(Store());
        var plans = Enumerable.Range(0, PlanRegistry.MaxPlans + 3).Select(i => Plan(_start.AddMinutes(i))).ToList();
        foreach (var plan in plans)
        {
            await registry.StoreAsync(plan, CancellationToken.None);
        }

        var afterRestart = new PlanRegistry(Store());

        Assert.Equal((long)PlanRegistry.MaxPlans, await ScalarAsync("SELECT COUNT(*) FROM organization_plans;"));
        Assert.Null(await afterRestart.GetAsync(plans[0].Id, CancellationToken.None));
        Assert.NotNull(await afterRestart.GetAsync(plans[^1].Id, CancellationToken.None));
    }

    private static OrganizationPlan Plan(DateTimeOffset createdAt) => new()
    {
        Id = Guid.NewGuid(),
        RootKind = OrganizerRootKind.Inbox,
        RootPath = "/inbox",
        CreatedAt = createdAt,
        Items =
        [
            new PlanItem
            {
                SourcePath = "/inbox/Heat.1995.mkv",
                DestinationPath = "/movies/Heat (1995)/Heat (1995).mkv",
                DestinationRootKind = OrganizerRootKind.Movies,
                Class = MediaClass.Movie,
                Confidence = 72,
                Match = "Heat (1995)",
                Status = PlanItemStatus.RequiresReview,
                Reasons = ["The year is missing from TMDB's answer."],
                Steps = [new PlanStep(PlanStepKind.MoveFile, "/inbox/Heat.1995.mkv", "/movies/Heat (1995)/Heat (1995).mkv") { ExpectedSourceSize = 1234, ExpectedSourceLastWriteTicks = 5678 }],
                Collisions = [new PlanCollision(CollisionKind.DifferentMedia, "/movies/Heat (1995)/Heat (1995).mkv", "A file already has this name.") { SuggestedPath = "/movies/Heat (1995)/Heat (1995) [1].mkv" }],
                DuplicateCandidates = ["/inbox/Heat.1995.1080p.mkv"],
                DuplicateKey = "movie:tmdb:949",
            },
        ],
        OrphanSidecars = ["/inbox/lonely.srt"],
        Skipped = [new ScanSkip("/inbox/trickplay", ScanSkipReason.TrickplayFolder)],
    };

    private SqlitePlanStore Store() => new(_database, _clock, new CapturingLogger<SqlitePlanStore>());

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await _database.OpenConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = await _database.OpenConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
