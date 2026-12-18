using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Api;
using JumpStart.BackgroundJobs;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Planning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class InboxReviewServiceTests
{
    private static readonly DateTimeOffset _start = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeProbe _probe = new();
    private readonly ManualClock _clock = new(_start);
    private readonly PlanRegistry _plans = new();
    private readonly FakePlanner _planner = new();

    [Fact]
    public async Task FinishedFile_IsPlannedOnlyAfterTheInboxIsQuiet()
    {
        var service = Create();
        _probe.Set("/inbox/a.mkv", 100);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);

        Assert.False(await service.PrepareIfDueAsync(CancellationToken.None));
        _clock.Advance(InboxReviewService.QuietPeriod - TimeSpan.FromSeconds(1));
        Assert.False(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Equal(0, _planner.Calls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));

        Assert.Equal(1, _planner.Calls);
        Assert.Equal(0, service.WaitingCount);
        var latest = Assert.IsType<InboxReviewState>(service.Latest);
        Assert.NotNull(_plans.Get(latest.PlanId));
        Assert.Equal(1, latest.NewFiles);
    }

    [Fact]
    public async Task SeveralFiles_ShareOnePlan_AndCountsFollowTheStatuses()
    {
        var service = Create();
        _planner.Statuses = [PlanItemStatus.Ready, PlanItemStatus.Ready, PlanItemStatus.RequiresReview, PlanItemStatus.Blocked];
        foreach (var name in new[] { "a", "b", "c" })
        {
            _probe.Set($"/inbox/{name}.mkv", 100);
            await service.HandleAsync($"/inbox/{name}.mkv", CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(10));
        }

        _clock.Advance(InboxReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);

        Assert.Equal(1, _planner.Calls);
        var latest = Assert.IsType<InboxReviewState>(service.Latest);
        Assert.Equal((3, 2, 1, 1), (latest.NewFiles, latest.ReadyCount, latest.ReviewCount, latest.BlockedCount));
    }

    [Fact]
    public async Task UnchangedFileOfferedAgain_IsNotPlannedAgain_ButAChangedOneIs()
    {
        var service = Create();
        _probe.Set("/inbox/a.mkv", 100);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        _clock.Advance(InboxReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);

        // The periodic full scan offers the same, unchanged file.
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        Assert.Equal(0, service.WaitingCount);

        _probe.Set("/inbox/a.mkv", 200);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        Assert.Equal(1, service.WaitingCount);
    }

    [Fact]
    public async Task MissingFile_IsIgnored()
    {
        var service = Create();
        await service.HandleAsync("/inbox/gone.mkv", CancellationToken.None);

        Assert.Equal(0, service.WaitingCount);
    }

    [Fact]
    public async Task FailedPlan_IsReported_AndRetriedOnlyLaterOrOnANewFile()
    {
        var service = Create();
        _planner.Failure = new InvalidOperationException("Manual organization is disabled in the plugin configuration.");
        _probe.Set("/inbox/a.mkv", 100);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        _clock.Advance(InboxReviewService.QuietPeriod);

        Assert.False(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Equal("Manual organization is disabled in the plugin configuration.", service.LastError);
        Assert.Equal(1, service.WaitingCount);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await service.PrepareIfDueAsync(CancellationToken.None);
        Assert.Equal(1, _planner.Calls);

        _planner.Failure = null;
        _clock.Advance(InboxReviewService.RetryDelay);
        Assert.True(await service.PrepareIfDueAsync(CancellationToken.None));
        Assert.Null(service.LastError);
    }

    [Fact]
    public async Task UnexpectedFailure_GivesAGenericMessage()
    {
        var service = Create();
        _planner.Failure = new UnauthorizedAccessException("secret path detail");
        _probe.Set("/inbox/a.mkv", 100);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        _clock.Advance(InboxReviewService.QuietPeriod);

        await service.PrepareIfDueAsync(CancellationToken.None);

        Assert.Equal("The inbox could not be planned. See the server log for details.", service.LastError);
    }

    [Fact]
    public async Task ScheduledTask_PlansTheInboxEvenWithNothingWaiting()
    {
        var service = Create();
        var task = new InboxPlanTask(service);
        var progress = new List<double>();

        await task.ExecuteAsync(new Progress(progress), CancellationToken.None);

        Assert.Equal(1, _planner.Calls);
        var latest = Assert.IsType<InboxReviewState>(service.Latest);
        Assert.NotNull(_plans.Get(latest.PlanId));
        Assert.Equal(0, latest.NewFiles);
        Assert.Equal([100d], progress);
        Assert.Empty(task.GetDefaultTriggers());
        Assert.Equal("Jump Start", task.Category);
    }

    [Fact]
    public async Task ScheduledTask_ReportsAFailedPlanAsAFailedRun()
    {
        var service = Create();
        _planner.Failure = new InvalidOperationException("The selected organizer root has not been configured.");
        var task = new InboxPlanTask(service);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => task.ExecuteAsync(new Progress([]), CancellationToken.None));

        Assert.Equal("The selected organizer root has not been configured.", error.Message);
        Assert.Null(service.Latest);
    }

    [Fact]
    public void Service_HasNoWayToMoveFiles()
    {
        var parameters = typeof(InboxReviewService).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();

        Assert.DoesNotContain(typeof(SafeFileOperationService), parameters);
        Assert.DoesNotContain(typeof(IFileOperationGateway), parameters);
    }

    [Fact]
    public async Task Controller_ReportsThePreparedPlan_AndReturnsIt()
    {
        var service = Create();
        _probe.Set("/inbox/a.mkv", 100);
        await service.HandleAsync("/inbox/a.mkv", CancellationToken.None);
        var controller = new OrganizationController(_planner, null!, null!, _plans, service);

        var before = Assert.IsType<InboxReviewResponse>(controller.GetInboxReview().Value);
        Assert.Equal(1, before.WaitingFiles);
        Assert.Equal("/inbox/a.mkv", Assert.Single(before.Waiting).Path);
        Assert.Null(Assert.Single(before.Waiting).NextCheckAt);
        Assert.Empty(before.Arriving);
        Assert.Null(before.PlanId);

        _clock.Advance(InboxReviewService.QuietPeriod);
        await service.PrepareIfDueAsync(CancellationToken.None);
        var after = Assert.IsType<InboxReviewResponse>(controller.GetInboxReview().Value);

        Assert.True(after.PlanAvailable);
        Assert.Equal(0, after.WaitingFiles);
        var plan = Assert.IsType<OrganizationPlanResponse>(controller.GetPlan(after.PlanId!.Value).Value);
        Assert.Equal(after.PlanId, plan.Id);
        Assert.IsType<NotFoundResult>(controller.GetPlan(Guid.NewGuid()).Result);
    }

    private InboxReviewService Create()
        => new(_planner, _plans, _probe, _clock, NullLogger<InboxReviewService>.Instance);

    private sealed class Progress(List<double> values) : IProgress<double>
    {
        public void Report(double value) => values.Add(value);
    }

    private sealed class FakePlanner : OrganizationPlanner
    {
        public FakePlanner()
            : base(new ThrowingEnricher(), new FixedConfiguration())
        {
        }

        public int Calls { get; private set; }

        public Exception? Failure { get; set; }

        public IReadOnlyList<PlanItemStatus> Statuses { get; set; } = [PlanItemStatus.Ready];

        public override Task<OrganizationPlan> PlanConfiguredRootAsync(OrganizerRootKind rootKind, CancellationToken cancellationToken)
        {
            Calls++;
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(new OrganizationPlan
            {
                Id = Guid.NewGuid(),
                RootKind = rootKind,
                RootPath = "/inbox",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [.. Statuses.Select((status, index) => new PlanItem
                {
                    SourcePath = $"/inbox/{index}.mkv",
                    DestinationPath = $"/movies/{index}/{index}.mkv",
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

    private sealed class ThrowingEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeProbe : IFileProbe
    {
        private readonly Dictionary<string, FileSnapshot> _files = new(StringComparer.Ordinal);

        public void Set(string path, long length) => _files[path] = new FileSnapshot(length, _start, false);

        public FileSnapshot? Probe(string path) => _files.GetValueOrDefault(path);

        public bool IsFreeOfWriters(string path) => true;
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
