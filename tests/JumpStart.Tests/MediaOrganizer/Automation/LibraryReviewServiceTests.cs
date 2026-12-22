using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Jellyfin;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Tests.FileOperations;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class LibraryReviewServiceTests
{
    private static readonly string _media = Path.Combine(Path.GetTempPath(), "jumpstart-library-review");
    private static readonly string _movies = Path.Combine(_media, "movies");
    private static readonly string _tv = Path.Combine(_media, "tv");
    private static readonly DateTimeOffset _start = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private readonly ManualClock _clock = new(_start);
    private readonly PlanRegistry _plans = new();
    private readonly FixedConfiguration _configuration = new();
    private readonly FakePlanner _planner;

    public LibraryReviewServiceTests()
    {
        _configuration.Current.MoviesRootPath = _movies;
        _configuration.Current.TvRootPath = _tv;
        _configuration.Current.InboxRootPath = Path.Combine(_movies, "incoming");
        _configuration.Current.EnableLibraryItemPlanning = true;
        _planner = new FakePlanner(_configuration);
    }

    [Fact]
    public void Setting_IsOffByDefault_AndNothingIsKeptThen()
    {
        Assert.False(new PluginConfiguration().EnableLibraryItemPlanning);
        _configuration.Current.EnableLibraryItemPlanning = false;
        var service = Create();

        Assert.False(service.Add(Path.Combine(_movies, "a.mkv")));
        Assert.Equal(0, service.WaitingCount);
    }

    [Theory]
    [InlineData("elsewhere")]
    [InlineData("inbox")]
    [InlineData("root")]
    [InlineData("relative")]
    [InlineData("empty")]
    [InlineData("null")]
    public void ItemOutsideALibraryRoot_OrInTheInbox_IsIgnored(string kind)
    {
        var service = Create();
        var path = kind switch
        {
            "elsewhere" => Path.Combine(_media, "elsewhere", "a.mkv"),
            "inbox" => Path.Combine(_movies, "incoming", "a.mkv"),
            "root" => _movies,
            "relative" => Path.Combine("movies", "a.mkv"),
            "empty" => string.Empty,
            _ => null,
        };

        Assert.False(service.Add(path));
        Assert.Equal(0, service.WaitingCount);
    }

    [Fact]
    public async Task AddedItems_ArePlannedAfterTheScanIsQuiet_OnlyThoseItems_OnePlanPerRoot()
    {
        var service = Create();
        Assert.True(service.Add(Path.Combine(_movies, "A.2001.mkv")));
        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(service.Add(Path.Combine(_tv, "Show", "S01E01.mkv")));
        Assert.True(service.Add(Path.Combine(_movies, "B.2002.mkv")));
        Assert.Equal(3, service.WaitingCount);

        _clock.Advance(LibraryReviewService.QuietPeriod - TimeSpan.FromSeconds(1));
        Assert.False(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Empty(_planner.Calls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));

        Assert.Equal(0, service.WaitingCount);
        Assert.Equal(2, _planner.Calls.Count);
        var movies = Assert.Single(_planner.Calls, call => call.Kind == OrganizerRootKind.Movies);
        Assert.Equal([Path.Combine(_movies, "A.2001.mkv"), Path.Combine(_movies, "B.2002.mkv")], movies.Paths.Order(StringComparer.Ordinal));
        var latest = service.GetLatest();
        Assert.Equal([OrganizerRootKind.Movies, OrganizerRootKind.Tv], latest.Select(state => state.RootKind));
        foreach (var state in latest)
        {
            Assert.NotNull(await _plans.GetAsync(state.PlanId, CancellationToken.None));
        }
        Assert.Equal(2, latest[0].NewItems);
    }

    [Fact]
    public async Task PlanWithNothingToDo_DoesNotReplaceAPlanThatStillWaits()
    {
        var service = Create();
        service.Add(Path.Combine(_movies, "A.2001.mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);
        var first = Assert.Single(service.GetLatest());

        // For example the new path of a film Jump Start has just moved.
        _planner.Statuses = [PlanItemStatus.AlreadyOrganized];
        service.Add(Path.Combine(_movies, "A (2001)", "A (2001).mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));

        Assert.Equal(first, Assert.Single(service.GetLatest()));
        Assert.Equal(0, service.WaitingCount);
    }

    [Fact]
    public async Task CountsFollowTheStatuses()
    {
        var service = Create();
        _planner.Statuses = [PlanItemStatus.Ready, PlanItemStatus.RequiresReview, PlanItemStatus.Blocked, PlanItemStatus.AlreadyOrganized];
        service.Add(Path.Combine(_movies, "A.2001.mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);

        var state = Assert.Single(service.GetLatest());
        Assert.Equal((1, 1, 1), (state.ReadyCount, state.ReviewCount, state.BlockedCount));
    }

    [Fact]
    public async Task FailedPlan_IsReported_KeepsTheItems_AndIsRetriedLater()
    {
        var service = Create();
        _planner.Failure = new InvalidOperationException("Manual organization is disabled in the plugin configuration.");
        service.Add(Path.Combine(_movies, "A.2001.mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);

        Assert.False(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Equal("Manual organization is disabled in the plugin configuration.", service.LastError);
        Assert.Equal(1, service.WaitingCount);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await service.PrepareIfDueAsync(CancellationToken.None);
        Assert.Single(_planner.Calls);

        _planner.Failure = null;
        _clock.Advance(LibraryReviewService.RetryDelay);
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Null(service.LastError);
        Assert.Equal(0, service.WaitingCount);
    }

    [Fact]
    public async Task UnexpectedFailure_GivesAGenericMessage()
    {
        var service = Create();
        _planner.Failure = new UnauthorizedAccessException("secret path detail");
        service.Add(Path.Combine(_movies, "A.2001.mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);

        await service.PrepareIfDueAsync(CancellationToken.None);

        Assert.Equal("The new library items could not be planned. See the server log for details.", service.LastError);
    }

    [Fact]
    public void Service_HasNoWayToMoveFiles()
    {
        var parameters = typeof(LibraryReviewService).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();

        Assert.DoesNotContain(typeof(SafeFileOperationService), parameters);
        Assert.DoesNotContain(typeof(IFileOperationGateway), parameters);
    }

    [Fact]
    public async Task Controller_ReportsThePreparedPlans()
    {
        var service = Create();
        var controller = new OrganizationController(_planner, null!, _configuration, _plans, null, service);
        service.Add(Path.Combine(_movies, "A.2001.mkv"));

        var before = Assert.IsType<LibraryReviewResponse>((await controller.GetLibraryReview(CancellationToken.None)).Value);
        Assert.True(before.Enabled);
        Assert.Equal(1, before.WaitingItems);
        Assert.Empty(before.Plans);

        _clock.Advance(LibraryReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);
        var after = Assert.IsType<LibraryReviewResponse>((await controller.GetLibraryReview(CancellationToken.None)).Value);

        var plan = Assert.Single(after.Plans);
        Assert.True(plan.PlanAvailable);
        Assert.Equal(OrganizerRootKind.Movies, plan.RootKind);
        Assert.Equal(1, plan.ReadyCount);
        Assert.IsType<OrganizationPlanResponse>((await controller.GetPlan(plan.PlanId, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task Controller_WithoutTheService_ReportsOnlyTheSetting()
    {
        _configuration.Current.EnableLibraryItemPlanning = false;
        var controller = new OrganizationController(_planner, null!, _configuration, _plans);

        var response = Assert.IsType<LibraryReviewResponse>((await controller.GetLibraryReview(CancellationToken.None)).Value);

        Assert.False(response.Enabled);
        Assert.Empty(response.Plans);
    }

    [Fact]
    public async Task Listener_PassesAddedFilms_SubscribesOnce_AndUnsubscribes()
    {
        var service = Create();
        var subscriptions = new List<string>();
        var library = DispatchProxy.Create<ILibraryManager, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        ((JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy)(object)library).Handler = (method, _) =>
        {
            subscriptions.Add(method.Name);
            return null;
        };
        using var listener = new LibraryItemAddedListener(library, service, NullLogger<LibraryItemAddedListener>.Instance);

        await listener.StartAsync(CancellationToken.None);
        await listener.StartAsync(CancellationToken.None);
        listener.OnItemAdded(null, new ItemChangeEventArgs { Item = new Movie { Path = Path.Combine(_movies, "A.2001.mkv") } });
        listener.OnItemAdded(null, new ItemChangeEventArgs { Item = new Folder { Path = Path.Combine(_movies, "Folder") } });
        listener.OnItemAdded(null, new ItemChangeEventArgs { Item = new Movie { Path = Path.Combine(_movies, "Virtual.mkv"), IsVirtualItem = true } });
        listener.OnItemAdded(null, new ItemChangeEventArgs());
        listener.OnItemAdded(null, null!);
        await listener.StopAsync(CancellationToken.None);

        Assert.Equal(1, service.WaitingCount);
        Assert.Equal(["add_ItemAdded", "remove_ItemAdded"], subscriptions);
    }

    [Fact]
    public void Listener_NeverThrows_WhenTheServiceFails()
    {
        var library = DispatchProxy.Create<ILibraryManager, JellyfinFileLibrarySynchronizerTests.JellyfinServiceProxy>();
        var throwing = new ThrowingConfiguration();
        var service = new LibraryReviewService(_planner, _plans, throwing, _clock, NullLogger<LibraryReviewService>.Instance);
        using var listener = new LibraryItemAddedListener(library, service, NullLogger<LibraryItemAddedListener>.Instance);

        listener.OnItemAdded(null, new ItemChangeEventArgs { Item = new Movie { Path = Path.Combine(_movies, "A.2001.mkv") } });

        Assert.Equal(0, service.WaitingCount);
    }

    [Fact]
    public async Task Restart_KeepsEachRootsPreparedPlan()
    {
        var store = new InMemoryPlanStore();
        var service = Create(new PlanRegistry(store), store);
        service.Add(Path.Combine(_movies, "A.2001.mkv"));
        service.Add(Path.Combine(_tv, "Show", "S01E01.mkv"));
        _clock.Advance(LibraryReviewService.QuietPeriod);
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));
        var before = service.GetLatest();

        var restartedPlans = new PlanRegistry(store);
        var restarted = Create(restartedPlans, store);
        var controller = new OrganizationController(_planner, null!, _configuration, restartedPlans, libraryReview: restarted);
        var response = Assert.IsType<LibraryReviewResponse>((await controller.GetLibraryReview(CancellationToken.None)).Value);

        Assert.Equal(before, restarted.GetLatest());
        Assert.Equal(before.Select(state => state.PlanId), response.Plans.Select(plan => plan.PlanId));
        Assert.All(response.Plans, plan => Assert.True(plan.PlanAvailable));
    }

    private LibraryReviewService Create()
        => new(_planner, _plans, _configuration, _clock, NullLogger<LibraryReviewService>.Instance);

    private LibraryReviewService Create(PlanRegistry plans, InMemoryPlanStore store)
        => new(_planner, plans, _configuration, _clock, NullLogger<LibraryReviewService>.Instance, store);

    private sealed class FakePlanner(IPluginConfigurationAccessor configuration) : OrganizationPlanner(new ThrowingEnricher(), configuration)
    {
        public List<(OrganizerRootKind Kind, IReadOnlyCollection<string> Paths)> Calls { get; } = [];

        public Exception? Failure { get; set; }

        public IReadOnlyList<PlanItemStatus> Statuses { get; set; } = [PlanItemStatus.Ready];

        public override Task<OrganizationPlan> PlanConfiguredRootItemsAsync(OrganizerRootKind rootKind, IReadOnlyCollection<string> videoPaths, CancellationToken cancellationToken)
        {
            Calls.Add((rootKind, videoPaths));
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(new OrganizationPlan
            {
                Id = Guid.NewGuid(),
                RootKind = rootKind,
                RootPath = _movies,
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [.. Statuses.Select((status, index) => new PlanItem
                {
                    SourcePath = Path.Combine(_movies, $"{index}.mkv"),
                    DestinationPath = Path.Combine(_movies, $"{index}", $"{index}.mkv"),
                    Class = MediaClass.Movie,
                    Status = status,
                })],
            });
        }
    }

    private sealed class FixedConfiguration : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current { get; } = new();
    }

    private sealed class ThrowingConfiguration : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current => throw new InvalidOperationException("Injected configuration failure.");
    }

    private sealed class ThrowingEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
