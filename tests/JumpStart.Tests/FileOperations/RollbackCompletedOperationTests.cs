using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.FileOperations;

public sealed class RollbackCompletedOperationTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private JumpStartDatabase? _database;
    private SafeFileOperationService? _service;

    public void Dispose()
    {
        _service?.Dispose();
        _database?.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task RollbackCompleted_MovesFilesBackToOriginalPaths()
    {
        var (service, journal, root, source, destination, _) = await CreateCompletedOperationAsync();

        var result = await service.RollbackCompletedOperationAsync(GetSingleOperationId(journal), CancellationToken.None);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
        Assert.Equal("video", await File.ReadAllTextAsync(source, CancellationToken.None));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task RollbackCompleted_RefusesWhenOriginalPathIsOccupied()
    {
        var (service, journal, root, source, destination, _) = await CreateCompletedOperationAsync();
        await File.WriteAllTextAsync(source, "different", CancellationToken.None);

        var operationId = GetSingleOperationId(journal);
        var result = await service.RollbackCompletedOperationAsync(operationId, CancellationToken.None);

        Assert.Equal(OperationState.NeedsAttention, result.State);
        // Nothing was overwritten.
        Assert.Equal("different", await File.ReadAllTextAsync(source, CancellationToken.None));
        Assert.True(File.Exists(destination));
    }

    [Fact]
    public async Task RollbackCompleted_DryRunOn_RefusesWithoutChanges()
    {
        var (service, journal, root, source, destination, _) = await CreateCompletedOperationAsync();
        var dryRunService = new SafeFileOperationService(
            journal,
            new FixedConfiguration(new PluginConfiguration { MoviesRootPath = root, DryRun = true }),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => dryRunService.RollbackCompletedOperationAsync(GetSingleOperationId(journal), CancellationToken.None));
        Assert.True(File.Exists(destination));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task RollbackCompleted_RootNoLongerConfigured_Refuses()
    {
        var (service, journal, root, source, destination, _) = await CreateCompletedOperationAsync();
        var movedRootService = new SafeFileOperationService(
            journal,
            new FixedConfiguration(new PluginConfiguration { MoviesRootPath = _temp.Combine("other-root"), DryRun = false }),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => movedRootService.RollbackCompletedOperationAsync(GetSingleOperationId(journal), CancellationToken.None));
        Assert.True(File.Exists(destination));
    }

    [Fact]
    public async Task RollbackCompleted_UnknownOperation_ThrowsKeyNotFound()
    {
        var (service, journal, _, _, _, _) = await CreateCompletedOperationAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => service.RollbackCompletedOperationAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task RollbackCompleted_ExecutingState_Refuses()
    {
        var (service, journal, root, source, destination) = await CreateExecutingOperationAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RollbackCompletedOperationAsync(GetSingleOperationId(journal), CancellationToken.None));
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
    }

    private static Guid GetSingleOperationId(SqliteOperationJournal journal)
        => Assert.Single(journal.GetHistoryAsync(new OperationHistoryQuery(), CancellationToken.None).GetAwaiter().GetResult()).Id;

    private async Task<(SafeFileOperationService Service, SqliteOperationJournal Journal, string Root, string Source, string Destination, PluginConfiguration Settings)> CreateCompletedOperationAsync(
        PluginConfiguration? rollbackConfiguration = null)
    {
        var root = _temp.Combine("movies-" + Guid.NewGuid().ToString("N")[..8]);
        var sourceFolder = Path.Combine(root, "inbox");
        Directory.CreateDirectory(sourceFolder);
        var source = Path.Combine(sourceFolder, "Arrival_final.mkv");
        var destination = Path.Combine(root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        await File.WriteAllTextAsync(source, "video", CancellationToken.None);

        _database = new JumpStartDatabase(_temp.Combine("data", Guid.NewGuid().ToString("N")[..8], "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await _database.InitializeAsync(CancellationToken.None);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        var settings = new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        IFileOperationGateway gateway = new NoOpFileOperationGateway();
        var service = new SafeFileOperationService(journal, new FixedConfiguration(settings), gateway);
        _service = service;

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
        var plan = new OrganizationPlan
        {
            Id = Guid.NewGuid(),
            RootKind = OrganizerRootKind.Movies,
            RootPath = root,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [item],
        };

        var executed = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);
        Assert.Equal(OperationState.Completed, executed.State);
        return (service, journal, root, source, destination, settings);
    }

    private async Task<(SafeFileOperationService Service, SqliteOperationJournal Journal, string Root, string Source, string Destination)> CreateExecutingOperationAsync()
    {
        var root = _temp.Combine("movies-exec-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "Movie.mkv");
        await File.WriteAllTextAsync(source, "video", CancellationToken.None);

        _database = new JumpStartDatabase(_temp.Combine("data", Guid.NewGuid().ToString("N")[..8], "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await _database.InitializeAsync(CancellationToken.None);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        var service = new SafeFileOperationService(journal, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = root, DryRun = false }), new NoOpFileOperationGateway());
        _service = service;

        var operationId = Guid.NewGuid();
        await journal.BeginAsync(operationId, root, [new PlanStep(PlanStepKind.MoveFile, source, Path.Combine(root, "out.mkv"))], CancellationToken.None);
        await journal.UpdateOperationAsync(operationId, OperationState.Executing, null, CancellationToken.None);
        return (service, journal, root, source, Path.Combine(root, "out.mkv"));
    }

    private sealed class FixedConfiguration : IPluginConfigurationAccessor
    {
        public FixedConfiguration(PluginConfiguration current) => Current = current;

        public PluginConfiguration Current { get; }
    }
}
