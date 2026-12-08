using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.BackgroundJobs;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.FileOperations;

public sealed class SafeFileOperationServiceTests : IDisposable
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
    public async Task ExecuteAsync_WithoutExplicitApproval_LeavesFilesUnchanged()
    {
        var (service, root, source, destination) = await CreateServiceAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: false, TestContext.Current.CancellationToken));

        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task ExecuteAsync_WhenDryRunIsEnabled_LeavesFilesUnchanged()
    {
        var config = new PluginConfiguration { MoviesRootPath = _temp.Path, DryRun = true };
        var (service, root, source, destination) = await CreateServiceAsync(new FakeFileOperationGateway(), config);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task ExecuteAsync_MovesVideoAndSidecar_AndPersistsVerifiedJournal()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.False(File.Exists(source));
        Assert.False(File.Exists(sidecar));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecarDestination, TestContext.Current.CancellationToken));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal(3, operation.Steps.Count);
        Assert.All(operation.Steps, step => Assert.Equal(OperationStepState.Done, step.State));
        Assert.True(operation.Steps[0].DirectoryCreated);
        Assert.NotNull(operation.Steps[1].Sha256);
        Assert.NotNull(operation.Steps[2].Sha256);
    }

    [Fact]
    public async Task ExecuteAsync_WhenDestinationExists_DoesNotOverwriteOrStartJournal()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(destination, "existing", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("existing", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Empty(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExecuteAsync_WhenSidecarMoveFails_RollsBackVideoAndCreatedFolders()
    {
        var gateway = new FakeFileOperationGateway(failOnMove: 2);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[0].State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[2].State);
    }

    [Fact]
    public async Task ExecuteAsync_WhenGatewayReportsCrossVolume_CopiesAndRetainsSource()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(destination)!, "*.jumpstart-tmp-*"));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.True(operation.Steps[1].SourceRetained);
    }

    [Fact]
    public async Task ExecuteAsync_WhenRetainedSourceChangesBeforeRollback_PreservesVerifiedCopyForAttention()
    {
        var root = _temp.Combine("movies");
        var source = Path.Combine(root, "inbox", "Arrival_final.mkv");
        var gateway = new FakeFileOperationGateway(failOnMove: 3, forceCrossVolumeForMediaFiles: true, mutatePathOnFailure: source);
        var (service, _, _, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.NeedsAttention, result.State);
        Assert.Equal("changed source", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(sidecar));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPlanSourceIsMissing_RejectsBeforeWritingJournal()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        File.Delete(source);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
        Assert.Empty(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExecuteAsync_WhenSourceChangedAfterPreview_RejectsBeforeWritingJournal()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        await File.WriteAllTextAsync(source, "replacement content", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
        Assert.Empty(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_MarksInterruptedOperationForAttention_WithoutChangingFiles()
    {
        var (_, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, 5, null, "ABCD", false, false, TestContext.Current.CancellationToken);
        var recovery = new OperationRecoveryService(journal, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Started, operation.Steps[1].State);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
    }

    private async Task<(SafeFileOperationService Service, string Root, string Source, string Destination)> CreateServiceAsync(FakeFileOperationGateway gateway, PluginConfiguration? configuration = null)
    {
        var (service, root, source, destination, _) = await CreateServiceWithJournalAsync(gateway, configuration);
        return (service, root, source, destination);
    }

    private async Task<(SafeFileOperationService Service, string Root, string Source, string Destination, IOperationJournal Journal)> CreateServiceWithJournalAsync(FakeFileOperationGateway gateway, PluginConfiguration? configuration = null)
    {
        var root = _temp.Combine("movies");
        var sourceFolder = Path.Combine(root, "inbox");
        Directory.CreateDirectory(sourceFolder);
        var source = Path.Combine(sourceFolder, "Arrival_final.mkv");
        var destination = Path.Combine(root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        await File.WriteAllTextAsync(source, "video");

        _database = CreateDatabase();
        await _database.InitializeAsync(TestContext.Current.CancellationToken);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        var settings = configuration ?? new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        var service = new SafeFileOperationService(journal, new FakeConfigurationAccessor(settings), gateway);
        _service = service;
        return (service, root, source, destination, journal);
    }

    private JumpStartDatabase CreateDatabase()
        => new(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);

    private static PlanItem CreateItem(string source, string destination, bool includeSidecar, string? sidecar = null, string? sidecarDestination = null)
    {
        var folder = Path.GetDirectoryName(destination)!;
        var steps = includeSidecar
            ? new[]
            {
                new PlanStep(PlanStepKind.CreateDirectory, null, folder),
                CreateMoveStep(source, destination),
                CreateMoveStep(sidecar!, sidecarDestination!),
            }
            : new[]
            {
                new PlanStep(PlanStepKind.CreateDirectory, null, folder),
                CreateMoveStep(source, destination),
            };

        return new PlanItem
        {
            SourcePath = source,
            DestinationPath = destination,
            Class = MediaClass.Movie,
            Status = PlanItemStatus.Ready,
            Steps = steps,
        };
    }

    private static OrganizationPlan CreatePlan(string root, PlanItem item)
        => new()
        {
            Id = Guid.NewGuid(),
            RootKind = OrganizerRootKind.Movies,
            RootPath = root,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [item],
        };

    private static PlanStep CreateMoveStep(string source, string destination)
    {
        var sourceInfo = new FileInfo(source);
        return new PlanStep(PlanStepKind.MoveFile, source, destination)
        {
            ExpectedSourceSize = sourceInfo.Exists ? sourceInfo.Length : null,
            ExpectedSourceLastWriteTicks = sourceInfo.Exists ? sourceInfo.LastWriteTimeUtc.Ticks : null,
        };
    }

    private sealed class FakeFileOperationGateway : IFileOperationGateway
    {
        private readonly int? _failOnMove;
        private readonly bool _forceCrossVolumeForMediaFiles;
        private readonly string? _mutatePathOnFailure;
        private int _moves;

        public FakeFileOperationGateway(int? failOnMove = null, bool forceCrossVolumeForMediaFiles = false, string? mutatePathOnFailure = null)
        {
            _failOnMove = failOnMove;
            _forceCrossVolumeForMediaFiles = forceCrossVolumeForMediaFiles;
            _mutatePathOnFailure = mutatePathOnFailure;
        }

        public void MoveFile(string sourcePath, string destinationPath)
        {
            _moves++;
            if (_moves == _failOnMove)
            {
                if (_mutatePathOnFailure is not null)
                {
                    File.WriteAllText(_mutatePathOnFailure, "changed source");
                }

                throw new IOException("Injected filesystem failure.");
            }

            if (_forceCrossVolumeForMediaFiles && !sourcePath.Contains(".jumpstart-tmp-", StringComparison.Ordinal))
            {
                throw new CrossDeviceFileMoveException("Injected cross-volume move.", new IOException("Cross device."));
            }

            File.Move(sourcePath, destinationPath, overwrite: false);
        }
    }
}
