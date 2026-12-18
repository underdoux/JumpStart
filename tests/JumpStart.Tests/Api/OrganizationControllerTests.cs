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
        _plans.Store(plan);

        var result = await _controller.ExecuteItem(plan.Id, plan.Items[0].SourcePath, approved: false, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.True(File.Exists(plan.Items[0].SourcePath));
    }

    [Fact]
    public async Task PlanThenExecute_MovesTheApprovedItem()
    {
        var plan = CreatePlan();
        _plans.Store(plan);
        var item = plan.Items[0];

        var result = await _controller.ExecuteItem(plan.Id, item.SourcePath, approved: true, CancellationToken.None);

        var value = Assert.IsType<OperationExecutionResult>(result.Value);
        Assert.Equal(OperationState.Completed, value.State);
        Assert.False(File.Exists(item.SourcePath));
        Assert.True(File.Exists(item.DestinationPath));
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

    private sealed class ThrowingEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

}
