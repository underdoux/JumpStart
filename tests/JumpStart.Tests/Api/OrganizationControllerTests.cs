using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class OrganizationControllerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly JumpStartDatabase _database;
    private readonly SqliteOperationJournal _journal;
    private readonly PlanRegistry _plans = new();
    private readonly SafeFileOperationService _operations;
    private readonly OrganizationController _controller;

    public OrganizationControllerTests()
    {
        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        _database.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
        _journal = new SqliteOperationJournal(_database, TimeProvider.System);
        _operations = new SafeFileOperationService(_journal, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root, DryRun = false }), new NoOpFileOperationGateway(), planRegistry: _plans);
        _controller = new OrganizationController(new NeverPlanner(), _operations, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root, DryRun = false }), _plans);
    }

    private string Root => _temp.Combine("movies");

    public void Dispose()
    {
        _operations.Dispose();
        _database.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Controller_RequiresAdministratorPolicy()
    {
        var attribute = Assert.Single(typeof(OrganizationController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, ((AuthorizeAttribute)attribute).Policy);
    }

    [Fact]
    public async Task ExecuteItem_UnknownPlan_IsNotFound()
    {
        var result = await _controller.ExecuteItem(Guid.NewGuid(), "whatever.mkv", approved: true, CancellationToken.None);
        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ExecuteItem_WithoutApproval_IsConflict()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);

        var result = await _controller.ExecuteItem(plan.Id, plan.Items[0].SourcePath, approved: false, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.True(File.Exists(plan.Items[0].SourcePath));
    }

    [Fact]
    public async Task PlanThenExecute_MovesTheApprovedItem()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var item = plan.Items[0];

        var result = await _controller.ExecuteItem(plan.Id, item.SourcePath, approved: true, CancellationToken.None);

        var value = Assert.IsType<OperationExecutionResult>(result.Value);
        Assert.Equal(OperationState.Completed, value.State);
        Assert.False(File.Exists(item.SourcePath));
        Assert.True(File.Exists(item.DestinationPath));
    }

    [Fact]
    public async Task PlanThenExecute_TakesTheMovedItemOutOfThePlan()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var item = plan.Items[0];

        await _controller.ExecuteItem(plan.Id, item.SourcePath, approved: true, CancellationToken.None);

        var reopened = Assert.IsType<OrganizationPlanResponse>((await _controller.GetPlan(plan.Id, CancellationToken.None)).Value);
        Assert.Empty(reopened.Items);
        Assert.IsType<NotFoundResult>((await _controller.ExecuteItem(plan.Id, item.SourcePath, approved: true, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task ExecuteThatDoesNotMove_KeepsTheItemInThePlan()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var item = plan.Items[0];
        Directory.CreateDirectory(Path.GetDirectoryName(item.DestinationPath)!);
        await File.WriteAllTextAsync(item.DestinationPath!, "another film", CancellationToken.None);

        await _controller.ExecuteItem(plan.Id, item.SourcePath, approved: true, CancellationToken.None);

        Assert.True(File.Exists(item.SourcePath));
        var reopened = Assert.IsType<OrganizationPlanResponse>((await _controller.GetPlan(plan.Id, CancellationToken.None)).Value);
        Assert.Single(reopened.Items);
    }

    [Fact]
    public async Task PlanThenExecute_WiredLikeTheServer_FindsTheGeneratedPlan()
    {
        // Built through dependency injection with the public constructors, as Jellyfin builds them, so the
        // controller and the executor must share one plan registry for an approval to reach the plan.
        var plan = CreatePlan();
        var settings = new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root, DryRun = false });
        var services = new ServiceCollection();
        services.AddSingleton<IOperationJournal>(_journal);
        services.AddSingleton<IPluginConfigurationAccessor>(settings);
        services.AddSingleton<IFileLibrarySynchronizer, NoOpFileLibrarySynchronizer>();
        services.AddSingleton<PlanRegistry>();
        services.AddSingleton<SafeFileOperationService>();
        services.AddSingleton<OrganizationPlanner>(new FixedPlanner(plan));
        services.AddTransient<OrganizationController>();
        using var provider = services.BuildServiceProvider();
        var controller = provider.GetRequiredService<OrganizationController>();

        var planned = await controller.PlanRoot("Movies", CancellationToken.None);
        var response = Assert.IsType<OrganizationPlanResponse>(planned.Value);
        var result = await controller.ExecuteItem(response.Id, plan.Items[0].SourcePath, approved: true, CancellationToken.None);

        var value = Assert.IsType<OperationExecutionResult>(result.Value);
        Assert.Equal(OperationState.Completed, value.State);
        Assert.True(File.Exists(plan.Items[0].DestinationPath));
    }

    [Fact]
    public async Task PlanRoot_ReturnsDuplicateCandidates()
    {
        var plan = CreatePlan();
        var other = Path.Combine(Root, "inbox", "Arrival.2016.mp4");
        plan = plan with { Items = [plan.Items[0] with { DuplicateCandidates = [other], DuplicateKey = "movie:tmdb:329865||||" }] };
        var controller = new OrganizationController(new FixedPlanner(plan), _operations, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root, DryRun = false }), _plans);

        var planned = await controller.PlanRoot("Movies", CancellationToken.None);

        var response = Assert.IsType<OrganizationPlanResponse>(planned.Value);
        Assert.Equal([other], Assert.Single(response.Items).DuplicateCandidates);
    }

    [Fact]
    public async Task MatchCandidates_UnknownPlan_IsNotFound()
    {
        var result = await _controller.GetMatchCandidates(Guid.NewGuid(), "whatever.mkv", null, null, CancellationToken.None);
        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task MatchCandidates_ReturnsTheTmdbPageOfEachMatch()
    {
        var plan = CreatePlan();
        plan = plan with { Items = [plan.Items[0] with { Class = MediaClass.Episode }] };
        await _plans.StoreAsync(plan, CancellationToken.None);
        var planner = new MatchingPlanner { Candidates = [new ScoredCandidate(new MatchCandidate(MetadataSource.Tmdb, "1399", "Some Show") { OriginalTitle = "Some Show", Year = 2011 }, new ConfidenceScore(72), [])] };
        var controller = new OrganizationController(planner, _operations, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root }), _plans);

        var result = await controller.GetMatchCandidates(plan.Id, plan.Items[0].SourcePath, "Some Show", 2011, CancellationToken.None);

        var candidate = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<MatchCandidateResponse>>(result.Value));
        Assert.Equal("1399", candidate.TmdbId);
        Assert.Equal(72, candidate.Confidence);
        Assert.Null(candidate.OriginalTitle);
        Assert.Equal(new Uri("https://www.themoviedb.org/tv/1399"), candidate.TmdbUrl);
        Assert.Equal(("Some Show", 2011), (planner.LastTitle, planner.LastYear));
    }

    [Fact]
    public async Task MatchCandidates_RefusalsAreConflicts()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var refusing = new OrganizationController(new MatchingPlanner { Failure = new InvalidOperationException("Only a movie or an episode can be matched by hand.") }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);
        var offline = new OrganizationController(new MatchingPlanner { Failure = new ProviderUnavailableException("Tmdb is unavailable.") }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);

        Assert.IsType<ConflictObjectResult>((await refusing.GetMatchCandidates(plan.Id, plan.Items[0].SourcePath, null, null, CancellationToken.None)).Result);
        Assert.IsType<ConflictObjectResult>((await offline.GetMatchCandidates(plan.Id, plan.Items[0].SourcePath, null, null, CancellationToken.None)).Result);
        Assert.IsType<BadRequestObjectResult>((await refusing.GetMatchCandidates(plan.Id, plan.Items[0].SourcePath, null, 99, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task ChooseMatch_KeepsTheUpdatedPlanUnderTheSameId()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var updated = plan with { Items = [plan.Items[0] with { Reasons = ["You chose this match: TMDB movie 329865."] }] };
        var controller = new OrganizationController(new MatchingPlanner { Updated = updated }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);

        var result = await controller.ChooseMatch(plan.Id, plan.Items[0].SourcePath, "329865", CancellationToken.None);

        var response = Assert.IsType<OrganizationPlanResponse>(result.Value);
        Assert.Equal(plan.Id, response.Id);
        Assert.Same(updated, await _plans.GetAsync(plan.Id, CancellationToken.None));
        Assert.True(File.Exists(plan.Items[0].SourcePath));
    }

    [Fact]
    public async Task ChooseMatch_RefusalsKeepTheOldPlan()
    {
        var plan = CreatePlan();
        await _plans.StoreAsync(plan, CancellationToken.None);
        var badId = new OrganizationController(new MatchingPlanner { Failure = new ArgumentException("A TMDB ID is a positive number.") }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);
        var unknownId = new OrganizationController(new MatchingPlanner { Failure = new InvalidOperationException("TMDB has no movie with ID 9.") }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);
        var unknownItem = new OrganizationController(new MatchingPlanner { Failure = new KeyNotFoundException() }, _operations, new FixedConfiguration(new PluginConfiguration()), _plans);

        Assert.IsType<BadRequestObjectResult>((await badId.ChooseMatch(plan.Id, plan.Items[0].SourcePath, "x", CancellationToken.None)).Result);
        Assert.IsType<ConflictObjectResult>((await unknownId.ChooseMatch(plan.Id, plan.Items[0].SourcePath, "9", CancellationToken.None)).Result);
        Assert.IsType<NotFoundResult>((await unknownItem.ChooseMatch(plan.Id, "other.mkv", "9", CancellationToken.None)).Result);
        Assert.IsType<NotFoundResult>((await badId.ChooseMatch(Guid.NewGuid(), "other.mkv", "9", CancellationToken.None)).Result);
        Assert.Same(plan, await _plans.GetAsync(plan.Id, CancellationToken.None));
    }

    private OrganizationPlan CreatePlan()
    {
        var source = Path.Combine(Root, "inbox", "Arrival_final.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, "video");
        var destination = Path.Combine(Root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        var item = new PlanItem
        {
            SourcePath = source,
            DestinationPath = destination,
            Class = MediaClass.Movie,
            Status = PlanItemStatus.Ready,
            Steps =
            [
                new PlanStep(PlanStepKind.CreateDirectory, null, Path.GetDirectoryName(destination)!),
                new PlanStep(PlanStepKind.MoveFile, source, destination),
            ],
        };
        return new OrganizationPlan
        {
            Id = Guid.NewGuid(),
            RootKind = OrganizerRootKind.Movies,
            RootPath = Root,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [item],
        };
    }

    private sealed class FixedConfiguration : IPluginConfigurationAccessor
    {
        public FixedConfiguration(PluginConfiguration current) => Current = current;

        public PluginConfiguration Current { get; }
    }

    /// <summary>A planner that is never invoked in these controller tests.</summary>
    private sealed class NeverPlanner : OrganizationPlanner
    {
        public NeverPlanner()
            : base(new ThrowingEnricher(), new FixedConfiguration(new PluginConfiguration()))
        {
        }

        public override Task<OrganizationPlan> PlanConfiguredRootAsync(OrganizerRootKind rootKind, CancellationToken cancellationToken)
            => throw new NotSupportedException("Not exercised in these tests.");
    }

    /// <summary>A planner that returns one prepared plan.</summary>
    private sealed class FixedPlanner : OrganizationPlanner
    {
        private readonly OrganizationPlan _plan;

        public FixedPlanner(OrganizationPlan plan)
            : base(new ThrowingEnricher(), new FixedConfiguration(new PluginConfiguration()))
        {
            _plan = plan;
        }

        public override Task<OrganizationPlan> PlanConfiguredRootAsync(OrganizerRootKind rootKind, CancellationToken cancellationToken)
            => Task.FromResult(_plan);
    }

    /// <summary>A planner whose manual-match answers are set by the test.</summary>
    private sealed class MatchingPlanner : OrganizationPlanner
    {
        public MatchingPlanner()
            : base(new ThrowingEnricher(), new FixedConfiguration(new PluginConfiguration()))
        {
        }

        public IReadOnlyList<ScoredCandidate> Candidates { get; init; } = [];

        public OrganizationPlan? Updated { get; init; }

        public Exception? Failure { get; init; }

        public string? LastTitle { get; private set; }

        public int? LastYear { get; private set; }

        public override Task<IReadOnlyList<ScoredCandidate>> SearchMatchesAsync(OrganizationPlan plan, string sourcePath, string? title, int? year, CancellationToken cancellationToken)
        {
            (LastTitle, LastYear) = (title, year);
            return Failure is null ? Task.FromResult(Candidates) : Task.FromException<IReadOnlyList<ScoredCandidate>>(Failure);
        }

        public override Task<OrganizationPlan> PlanWithChosenMatchAsync(OrganizationPlan plan, string sourcePath, string tmdbId, CancellationToken cancellationToken)
            => Failure is null ? Task.FromResult(Updated!) : Task.FromException<OrganizationPlan>(Failure);
    }

    private sealed class ThrowingEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

}
