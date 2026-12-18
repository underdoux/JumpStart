using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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
    public void PhysicalGateway_WriteProbeRemovesItsTemporaryFile()
    {
        var directory = _temp.Combine("physical-probe");
        Directory.CreateDirectory(directory);
        var gateway = new PhysicalFileOperationGateway();

        gateway.ProbeWriteAccess(directory);

        Assert.Empty(Directory.GetFiles(directory, ".jumpstart-write-probe-*"));
    }

    [Fact]
    public void PhysicalGateway_ReportsAvailableSpaceForAnExistingDirectory()
    {
        var gateway = new PhysicalFileOperationGateway();

        var availableBytes = gateway.GetAvailableFreeSpace(_temp.Path);

        Assert.True(availableBytes > 0);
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
    public async Task ExecuteAsync_NotifiesJellyfinAndCompletesAfterDestinationIsFound()
    {
        var synchronizer = new FakeFileLibrarySynchronizer();
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal(1, synchronizer.BeginCalls);
        Assert.Equal(1, synchronizer.CompleteCalls);
        Assert.Equal(destination, synchronizer.LastPrimaryDestination);
        Assert.Contains(synchronizer.LastSteps, step => string.Equals(step.SourcePath, source, StringComparison.Ordinal));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.Completed, operation.State);
    }

    [Fact]
    public async Task ExecuteAsync_WhenJellyfinDoesNotFindDestination_RecordsSyncPendingForStartupRetry()
    {
        var synchronizer = new FakeFileLibrarySynchronizer(false, true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.SyncPending, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal(2, synchronizer.CompleteCalls);
    }

    [Fact]
    public async Task ExecuteAsync_JournalsWatchHistoryAndRestoresItAtTheDestination()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true, PlayCount = 1 }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal(new[] { source }, synchronizer.CapturedPaths);
        Assert.Equal(userId, Assert.Single(synchronizer.LastUserData).UserId);
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        var stored = Assert.Single(operation.UserData);
        Assert.Equal(userId, stored.UserId);
        Assert.True(stored.Played);
        Assert.Equal(1, stored.PlayCount);
    }

    [Fact]
    public async Task ExecuteAsync_WhenWatchHistoryCannotBeRead_MovesNothingAndJournalsNothing()
    {
        var synchronizer = new FakeFileLibrarySynchronizer { FailCapture = true };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<UserDataSnapshotException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
        Assert.Equal(0, synchronizer.BeginCalls);
        Assert.Empty(await journal.GetHistoryAsync(new OperationHistoryQuery(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SyncPendingRetry_RestoresTheJournaledWatchHistory()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer(false, true)
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, IsFavorite = true, PlaybackPositionTicks = 42 }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        Assert.Equal(OperationState.SyncPending, result.State);

        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, synchronizer.CompleteCalls);
        var restored = Assert.Single(synchronizer.LastUserData);
        Assert.Equal(userId, restored.UserId);
        Assert.True(restored.IsFavorite);
        Assert.Equal(42, restored.PlaybackPositionTicks);
    }

    [Fact]
    public async Task ManualRollback_CarriesWatchHistoryBackToTheOriginalPath()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true }],
        };
        var (service, root, source, destination, _) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);
        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        var rollback = await service.RollbackCompletedOperationAsync(result.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, rollback.State);
        Assert.True(File.Exists(source));
        Assert.Equal(new[] { source, destination }, synchronizer.CapturedPaths);
        Assert.Equal(source, synchronizer.LastPrimaryDestination);
        Assert.Equal(userId, Assert.Single(synchronizer.LastUserData).UserId);
    }

    [Fact]
    public async Task RecoveryAfterACrashedMove_RestoresTheWatchHistoryAtTheDestinationInTheBackground()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true, PlayCount = 2 }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Done));
        var item = CreateItem(source, destination, includeSidecar: false);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));
        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var recovered = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(recovered);
        Assert.Equal(OperationState.NeedsAttention, recovered.State);
        Assert.Equal(destination, recovered.UserDataRestorePath);
        Assert.Null(synchronizer.LastPrimaryDestination);

        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        Assert.Equal(destination, synchronizer.LastPrimaryDestination);
        var restored = Assert.Single(synchronizer.LastUserData);
        Assert.Equal(userId, restored.UserId);
        Assert.Equal(2, restored.PlayCount);
        var finished = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(finished);
        Assert.Null(finished.UserDataRestorePath);
        Assert.Equal(OperationState.NeedsAttention, finished.State);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryAfterACrashBeforeTheMove_OwesNoWatchHistoryRestore()
    {
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = Guid.NewGuid(), Played = true }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Started));
        var item = CreateItem(source, destination, includeSidecar: false);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));
        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));

        await new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance).RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationStepState.Failed, operation.Steps[1].State);
        Assert.Null(operation.UserDataRestorePath);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OwedWatchHistoryRestore_StaysOwedUntilJellyfinFindsTheFile()
    {
        var synchronizer = new FakeFileLibrarySynchronizer(true, false, true)
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = Guid.NewGuid(), Played = true }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Done));
        var item = CreateItem(source, destination, includeSidecar: false);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));
        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new[] { operationId }, await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));

        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(3, synchronizer.CompleteCalls);
    }

    [Fact]
    public async Task OwedWatchHistoryRestore_WaitsWithoutJellyfinWhileTheFileIsMissing()
    {
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = Guid.NewGuid(), Played = true }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Done));
        var item = CreateItem(source, destination, includeSidecar: false);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));
        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);
        var callsAfterRecovery = synchronizer.CompleteCalls;
        var parked = destination + ".parked";
        File.Move(destination, parked);

        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        Assert.Equal(callsAfterRecovery, synchronizer.CompleteCalls);
        Assert.Equal(new[] { operationId }, await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ManualRollback_WhenJellyfinDoesNotFindTheRestoredFile_KeepsTheNewHistoryForTheBackgroundRestore()
    {
        var userId = Guid.NewGuid();
        var lastPlayed = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);
        var synchronizer = new FakeFileLibrarySynchronizer(true, false, true)
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true, PlayCount = 1 }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(), librarySynchronizer: synchronizer);
        var item = CreateItem(source, destination, includeSidecar: false);
        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        // Watched again and marked a favorite after the move.
        synchronizer.UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true, PlayCount = 2, IsFavorite = true, LastPlayedDate = lastPlayed }];
        var rollback = await service.RollbackCompletedOperationAsync(result.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, rollback.State);
        var owed = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(owed);
        Assert.Equal(source, owed.UserDataRestorePath);
        var kept = Assert.Single(owed.UserData);
        Assert.Equal(2, kept.PlayCount);
        Assert.True(kept.IsFavorite);
        Assert.Equal(lastPlayed, kept.LastPlayedDate);

        await new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance).RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        Assert.Equal(source, synchronizer.LastPrimaryDestination);
        Assert.True(Assert.Single(synchronizer.LastUserData).IsFavorite);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryThatFinishesAnInterruptedRollback_RestoresTheWatchHistoryAtTheOriginalPath()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Reverted));
        var item = CreateItem(source, destination, includeSidecar: false);
        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.RollbackCompletedOperationAsync(result.OperationId, TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(source, operation.UserDataRestorePath);

        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        Assert.Equal(source, synchronizer.LastPrimaryDestination);
        Assert.Equal(userId, Assert.Single(synchronizer.LastUserData).UserId);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApprovedRetryOfAnInterruptedRollback_CarriesTheWatchHistoryBack()
    {
        var userId = Guid.NewGuid();
        var synchronizer = new FakeFileLibrarySynchronizer
        {
            UserDataToCapture = [new UserDataSnapshot { UserId = userId, Played = true }],
        };
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, operationState: OperationState.RollingBack));
        var item = CreateItem(source, destination, includeSidecar: false);
        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.RollbackCompletedOperationAsync(result.OperationId, TestContext.Current.CancellationToken));

        var retry = await service.RollbackCompletedOperationAsync(result.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, retry.State);
        Assert.True(File.Exists(source));
        Assert.Equal(source, synchronizer.LastPrimaryDestination);
        Assert.Equal(userId, Assert.Single(synchronizer.LastUserData).UserId);
        Assert.Empty(await journal.GetUserDataRestoreIdsAsync(TestContext.Current.CancellationToken));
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
    public async Task ExecuteAsync_WhenDestinationWriteProbeFails_RejectsBeforeJournalOrMutation()
    {
        var gateway = new FakeFileOperationGateway(failWriteProbe: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        Assert.True(File.Exists(source));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        Assert.Empty(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, gateway.ProbeCalls);
        Assert.Equal(0, gateway.CreateDirectoryCalls);
        Assert.Equal(0, gateway.MoveCalls);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCrossVolumeDestinationLacksSpace_StopsBeforeStagingAndRollsBackFolders()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, availableFreeSpace: 4);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Contains("Insufficient free space", result.ErrorMessage, StringComparison.Ordinal);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        Assert.Equal(1, gateway.AvailableSpaceChecks);
        Assert.Equal(1, gateway.MoveCalls);
        Assert.Empty(Directory.GetFiles(root, "*.jumpstart-tmp-*", SearchOption.AllDirectories));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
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
    public async Task ExecuteAsync_WhenRemovalIsOn_RemovesVerifiedOriginalsAfterEveryStep()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Null(result.ErrorMessage);
        Assert.False(File.Exists(source));
        Assert.False(File.Exists(sidecar));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecarDestination, TestContext.Current.CancellationToken));
        Assert.Equal(2, gateway.DeletedSources);
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.All(operation.Steps.Skip(1), step =>
        {
            Assert.Equal(OperationStepState.Done, step.State);
            Assert.False(step.SourceRetained);
        });
    }

    [Fact]
    public async Task ExecuteAsync_WhenRemovalIsOnButMoveIsSameVolume_DeletesNothing()
    {
        var gateway = new FakeFileOperationGateway();
        var (service, root, source, destination, _) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal(0, gateway.DeletedSources);
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExecuteAsync_WhenOriginalCannotBeRemoved_KeepsItAndCompletesWithNote()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, failSourceDelete: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Contains("kept", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.True(operation.Steps[1].SourceRetained);
    }

    [Fact]
    public async Task ExecuteAsync_CrashBeforeOriginalRemoval_RecoveryKeepsBothCopies()
    {
        // Verifications: staging copy, published copy, copy in the step, original in the step, then the removal checks
        // the copy (5) and the original (6). The crash comes after the last check and before the removal intent.
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashAfterVerificationNumber: 6);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.True(operation.Steps[1].SourceRetained);
        Assert.Equal(0, gateway.DeletedSources);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExecuteAsync_CrashAfterOriginalRemoval_RecoveryRecordsItAsRemoved()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashAfterSourceDelete: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var interrupted = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(interrupted);
        Assert.Equal(OperationStepState.Started, interrupted.Steps[1].State);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.False(operation.Steps[1].SourceRetained);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ManualRollback_AfterOriginalRemoval_CopiesTheFileBack()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway, RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(source));

        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(source)!, "*.jumpstart-tmp-*"));
        var operation = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
    }

    [Fact]
    public async Task ManualRollback_CrashWhileCopyingBack_ApprovedRetryFinishes()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true), RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        using var crashing = new SafeFileOperationService(journal, new FakeConfigurationAccessor(RemovingOriginals()), new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashOnTemporaryVerification: true));
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => crashing.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(source)!, "*.jumpstart-tmp-*"));

        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);
        var interrupted = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(interrupted);
        Assert.Equal(OperationState.RollingBack, interrupted.State);
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));

        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(source)!, "*.jumpstart-tmp-*"));
    }

    [Fact]
    public async Task ManualRollback_CrashAfterCopyBackPublished_RecoveryAndRetryRemoveOnlyTheDestination()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true), RemovingOriginals());
        var item = CreateItem(source, destination, includeSidecar: false);
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        // Move 1 is refused as cross-volume; move 2 publishes the copied-back file at the original path.
        using var crashing = new SafeFileOperationService(journal, new FakeConfigurationAccessor(RemovingOriginals()), new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashAfterSuccessfulMove: 2));
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => crashing.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));

        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);
        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task ExecuteAsync_WhenRetainedSourceChangesBeforeRollback_PreservesVerifiedCopyForAttention()
    {
        var root = _temp.Combine("movies");
        var source = Path.Combine(root, "inbox", "Arrival_final.mkv");
        var gateway = new FakeFileOperationGateway(failOnMove: 3, forceCrossVolumeForMediaFiles: true, mutatePathOnFailure: source, mutationContent: "other");
        var (service, _, _, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.NeedsAttention, result.State);
        Assert.Equal("other", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(sidecar));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
    }

    [Fact]
    public async Task ExecuteAsync_WhenDestinationChangesBeforeRollback_LeavesItForAttention()
    {
        var root = _temp.Combine("movies");
        var destination = Path.Combine(root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        var gateway = new FakeFileOperationGateway(failOnMove: 2, mutatePathOnFailure: destination, mutationContent: "xxxxx");
        var (service, _, source, _, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        var result = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.NeedsAttention, result.State);
        Assert.False(File.Exists(source));
        Assert.Equal("xxxxx", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(sidecar));
        var operation = await journal.GetAsync(result.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOriginalPathBecomesOccupied_RefusesRollbackWithoutOverwrite()
    {
        var root = _temp.Combine("movies");
        var source = Path.Combine(root, "inbox", "Arrival_final.mkv");
        var gateway = new FakeFileOperationGateway(failOnMove: 2, createPathOnFailure: source);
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
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        var fingerprint = await GetFingerprintAsync(source);
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, fingerprint.Size, fingerprint.LastWriteTicks, fingerprint.Sha256, false, false, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(source, "changed source", TestContext.Current.CancellationToken);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Started, operation.Steps[1].State);
        Assert.Equal("changed source", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterJournalBeginLeavesFilesAndReconcilesTheOperation()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            journalDecorator: inner => new FaultingOperationJournal(inner, crashAfterBegin: true));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.All(operation.Steps, step => Assert.Equal(OperationStepState.Pending, step.State));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterDestinationDirectoryCreationRecordsTheCreatedDirectory()
    {
        var gateway = new FakeFileOperationGateway(crashAfterDirectoryCreate: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[0].State);
        Assert.True(operation.Steps[0].DirectoryCreated);
        Assert.True(Directory.Exists(Path.GetDirectoryName(destination)));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterDirectoryStepJournalCommitLeavesTheCreatedDirectory()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 0, stepState: OperationStepState.Done));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[0].State);
        Assert.True(Directory.Exists(Path.GetDirectoryName(destination)));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterMoveIntentCommitMarksTheUnappliedMoveFailed()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Started));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[1].State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterCompletedMoveJournalCommitPreservesThePublishedFile()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Done));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterDestinationVerificationReconcilesTheStartedMove()
    {
        var gateway = new FakeFileOperationGateway(crashAfterVerificationNumber: 1);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterStagingVerificationRemovesItsOwnUnpublishedCopy()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashOnTemporaryVerification: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var temporaryPath = destination + ".jumpstart-tmp-" + operationId.ToString("N") + "-1";
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[1].State);
        Assert.False(File.Exists(temporaryPath));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterSyncPendingJournalCommitRetriesOnlyJellyfinSynchronization()
    {
        var synchronizer = new FakeFileLibrarySynchronizer();
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            librarySynchronizer: synchronizer,
            journalDecorator: inner => new FaultingOperationJournal(inner, operationState: OperationState.SyncPending));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetSyncPendingIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RetryPendingLibrarySynchronizationAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.Completed, operation.State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal(1, synchronizer.CompleteCalls);
    }

    [Fact]
    public async Task RecoveryService_CrashDuringExecutionRollbackFinishesTheProvenRestore()
    {
        var gateway = new FakeFileOperationGateway(failOnMove: 2, crashAfterSuccessfulMove: 3);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[2].State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterRollbackStepJournalCommitFinishesTheProvenRestore()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(failOnMove: 2),
            journalDecorator: inner => new FaultingOperationJournal(inner, stepSequence: 1, stepState: OperationStepState.Reverted));
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterRolledBackOperationCommitPreservesTheFinalState()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(failOnMove: 2),
            journalDecorator: inner => new FaultingOperationJournal(inner, operationState: OperationState.RolledBack));
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.IsType<FaultingOperationJournal>(journal).OperationId;
        Assert.NotNull(operationId);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId.Value, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterRollbackVerificationKeepsRollingBackUntilAnApprovedRetry()
    {
        var gateway = new FakeFileOperationGateway(failOnMove: 2, crashAfterVerificationNumber: 2);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RollingBack, operation.State);
        Assert.Equal(OperationStepState.Started, operation.Steps[1].State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));

        var result = await service.RollbackCompletedOperationAsync(operationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterCompletedOperationCommitLeavesCompletedFilesAlone()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(
            new FakeFileOperationGateway(),
            journalDecorator: inner => new FaultingOperationJournal(inner, operationState: OperationState.Completed));
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.IsType<FaultingOperationJournal>(journal).OperationId;
        Assert.NotNull(operationId);
        var operation = await journal.GetAsync(operationId.Value, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.Completed, operation.State);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var unchanged = await journal.GetAsync(operation.Id, TestContext.Current.CancellationToken);
        Assert.NotNull(unchanged);
        Assert.Equal(OperationState.Completed, unchanged.State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_ReconcilesMoveThatCompletedBeforeJournalUpdate()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        var fingerprint = await GetFingerprintAsync(source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 0, OperationStepState.Done, null, null, null, false, true, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, fingerprint.Size, fingerprint.LastWriteTicks, fingerprint.Sha256, false, false, TestContext.Current.CancellationToken);
        File.Move(source, destination, overwrite: false);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.False(operation.Steps[1].SourceRetained);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_ReconcilesMoveAfterSimulatedCrashBetweenMoveAndJournalUpdate()
    {
        var gateway = new FakeFileOperationGateway(crashAfterSuccessfulMove: 1);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var interrupted = await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken);
        var operationId = Assert.Single(interrupted);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.False(File.Exists(source));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_ReconcilesPublishedCrossVolumeCopyAndRetainsBothFiles()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        var fingerprint = await GetFingerprintAsync(source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(destination, "video", TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(destination, new FileInfo(source).LastWriteTimeUtc);
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 0, OperationStepState.Done, null, null, null, false, true, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, fingerprint.Size, fingerprint.LastWriteTicks, fingerprint.Sha256, false, false, TestContext.Current.CancellationToken);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.True(operation.Steps[1].SourceRetained);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_ReconcilesPublishedCopyAfterSimulatedCrashBeforeJournalUpdate()
    {
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashAfterSuccessfulMove: 2);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.True(operation.Steps[1].SourceRetained);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_RemovesPartialStagingCopyWhenTheSourceIsIntact()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        var fingerprint = await GetFingerprintAsync(source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporaryPath = destination + ".jumpstart-tmp-" + operationId.ToString("N") + "-1";
        await File.WriteAllTextAsync(temporaryPath, "partial", TestContext.Current.CancellationToken);
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 0, OperationStepState.Done, null, null, null, false, true, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, fingerprint.Size, fingerprint.LastWriteTicks, fingerprint.Sha256, false, false, TestContext.Current.CancellationToken);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[1].State);
        Assert.False(File.Exists(temporaryPath));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_KeepsPartialStagingCopyWhenTheSourceChanged()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var operationId = Guid.NewGuid();
        var fingerprint = await GetFingerprintAsync(source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporaryPath = destination + ".jumpstart-tmp-" + operationId.ToString("N") + "-1";
        await File.WriteAllTextAsync(temporaryPath, "partial", TestContext.Current.CancellationToken);
        await journal.BeginAsync(operationId, root, item.Steps, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 0, OperationStepState.Done, null, null, null, false, true, TestContext.Current.CancellationToken);
        await journal.UpdateStepAsync(operationId, 1, OperationStepState.Started, fingerprint.Size, fingerprint.LastWriteTicks, fingerprint.Sha256, false, false, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(source, "changed source", TestContext.Current.CancellationToken);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);

        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Started, operation.Steps[1].State);
        Assert.Equal("partial", await File.ReadAllTextAsync(temporaryPath, TestContext.Current.CancellationToken));
        Assert.Equal("changed source", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterRetainedSourceVerificationRecordsTheRetainedCopy()
    {
        // Cross-volume verifications: staged copy, published copy (twice), then the retained source (4th).
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, crashAfterVerificationNumber: 4);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var item = CreateItem(source, destination, includeSidecar: false);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.Equal(OperationStepState.Done, operation.Steps[1].State);
        Assert.True(operation.Steps[1].SourceRetained);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryService_CrashAfterRetainedCopyDeletionDuringRollbackFinishesTheRestore()
    {
        // Move 1: video cross-device signal; move 2: publish the staged copy; move 3: the sidecar fails.
        var gateway = new FakeFileOperationGateway(forceCrossVolumeForMediaFiles: true, failOnMove: 3, crashAfterFileDelete: true);
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(gateway);
        var sidecar = Path.Combine(Path.GetDirectoryName(source)!, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);
        var item = CreateItem(source, destination, includeSidecar: true, sidecar, sidecarDestination);

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken));

        var operationId = Assert.Single(await journal.GetInProgressIdsAsync(TestContext.Current.CancellationToken));
        var interrupted = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(interrupted);
        Assert.Equal(OperationState.RollingBack, interrupted.State);
        Assert.Equal(1, gateway.DeletedFiles);
        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
        Assert.Equal(OperationStepState.Failed, operation.Steps[2].State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task ManualRollback_CrashAfterCreatedFolderRemoval_ApprovedRetryFinishes()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        Assert.Equal(OperationState.Completed, executed.State);
        var settings = new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        using var crashing = new SafeFileOperationService(journal, new FakeConfigurationAccessor(settings), new FakeFileOperationGateway(crashAfterDirectoryDelete: true));

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => crashing.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        var interrupted = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(interrupted);
        Assert.Equal(OperationState.RollingBack, interrupted.State);

        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        var operation = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.All(operation.Steps, step => Assert.Equal(OperationStepState.Reverted, step.State));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ManualRollback_RemovesEveryFolderLevelTheOperationCreated()
    {
        var (service, root, source, _, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var outer = Path.Combine(root, "Series (2008)");
        var inner = Path.Combine(outer, "Season 01");
        var destination = Path.Combine(inner, "Series - S01E01.mkv");
        var item = new PlanItem
        {
            SourcePath = source,
            DestinationPath = destination,
            Class = MediaClass.Episode,
            Status = PlanItemStatus.Ready,
            Steps =
            [
                new PlanStep(PlanStepKind.CreateDirectory, null, outer),
                new PlanStep(PlanStepKind.CreateDirectory, null, inner),
                CreateMoveStep(source, destination),
            ],
        };
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        Assert.Equal(OperationState.Completed, executed.State);

        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.False(Directory.Exists(inner));
        Assert.False(Directory.Exists(outer));
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        var operation = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.All(operation.Steps, step => Assert.Equal(OperationStepState.Reverted, step.State));
    }

    [Fact]
    public async Task ManualRollback_CrashAfterCreatedFolderRemoval_RecoveryFinishes()
    {
        var (service, root, source, destination, journal) = await CreateServiceWithJournalAsync(new FakeFileOperationGateway());
        var item = CreateItem(source, destination, includeSidecar: false);
        var executed = await service.ExecuteAsync(CreatePlan(root, item), item, approved: true, TestContext.Current.CancellationToken);
        var settings = new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        using var crashing = new SafeFileOperationService(journal, new FakeConfigurationAccessor(settings), new FakeFileOperationGateway(crashAfterDirectoryDelete: true));
        await Assert.ThrowsAsync<SimulatedProcessCrashException>(() => crashing.RollbackCompletedOperationAsync(executed.OperationId, TestContext.Current.CancellationToken));

        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(executed.OperationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[1].State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    private async Task<(SafeFileOperationService Service, string Root, string Source, string Destination)> CreateServiceAsync(FakeFileOperationGateway gateway, PluginConfiguration? configuration = null)
    {
        var (service, root, source, destination, _) = await CreateServiceWithJournalAsync(gateway, configuration);
        return (service, root, source, destination);
    }

    private async Task<(SafeFileOperationService Service, string Root, string Source, string Destination, IOperationJournal Journal)> CreateServiceWithJournalAsync(
        FakeFileOperationGateway gateway,
        PluginConfiguration? configuration = null,
        IFileLibrarySynchronizer? librarySynchronizer = null,
        Func<IOperationJournal, IOperationJournal>? journalDecorator = null)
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
        var operationJournal = journalDecorator?.Invoke(journal) ?? journal;
        var settings = configuration ?? new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        var service = librarySynchronizer is null
            ? new SafeFileOperationService(operationJournal, new FakeConfigurationAccessor(settings), gateway)
            : new SafeFileOperationService(operationJournal, new FakeConfigurationAccessor(settings), gateway, librarySynchronizer);
        _service = service;
        return (service, root, source, destination, operationJournal);
    }

    private PluginConfiguration RemovingOriginals()
        => new()
        {
            MoviesRootPath = _temp.Combine("movies"),
            DryRun = false,
            CrossVolumeSourcePolicy = CrossVolumeSourcePolicy.RemoveSourceAfterVerification,
        };

    private JumpStartDatabase CreateDatabase()
        => new(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);

    private static async Task<(long Size, long LastWriteTicks, string Sha256)> GetFingerprintAsync(string path)
    {
        var info = new FileInfo(path);
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        return (info.Length, info.LastWriteTimeUtc.Ticks, Convert.ToHexString(SHA256.HashData(bytes)));
    }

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
        private readonly bool _crashAfterDirectoryCreate;
        private readonly int? _failOnMove;
        private readonly bool _forceCrossVolumeForMediaFiles;
        private readonly string? _mutatePathOnFailure;
        private readonly string? _createPathOnFailure;
        private readonly string _mutationContent;
        private readonly int? _crashAfterSuccessfulMove;
        private readonly int? _crashAfterVerificationNumber;
        private readonly bool _crashOnTemporaryVerification;
        private readonly bool _failWriteProbe;
        private readonly long _availableFreeSpace;
        private readonly bool _crashAfterFileDelete;
        private readonly bool _crashAfterDirectoryDelete;
        private readonly bool _crashAfterSourceDelete;
        private readonly bool _failSourceDelete;
        private int _moves;
        private int _verifications;

        public FakeFileOperationGateway(
            int? failOnMove = null,
            bool forceCrossVolumeForMediaFiles = false,
            string? mutatePathOnFailure = null,
            string? createPathOnFailure = null,
            string mutationContent = "changed source",
            int? crashAfterSuccessfulMove = null,
            bool crashAfterDirectoryCreate = false,
            int? crashAfterVerificationNumber = null,
            bool crashOnTemporaryVerification = false,
            bool failWriteProbe = false,
            long availableFreeSpace = long.MaxValue,
            bool crashAfterFileDelete = false,
            bool crashAfterDirectoryDelete = false,
            bool crashAfterSourceDelete = false,
            bool failSourceDelete = false)
        {
            _crashAfterSourceDelete = crashAfterSourceDelete;
            _failSourceDelete = failSourceDelete;
            _crashAfterFileDelete = crashAfterFileDelete;
            _crashAfterDirectoryDelete = crashAfterDirectoryDelete;
            _crashAfterDirectoryCreate = crashAfterDirectoryCreate;
            _failOnMove = failOnMove;
            _forceCrossVolumeForMediaFiles = forceCrossVolumeForMediaFiles;
            _mutatePathOnFailure = mutatePathOnFailure;
            _createPathOnFailure = createPathOnFailure;
            _mutationContent = mutationContent;
            _crashAfterSuccessfulMove = crashAfterSuccessfulMove;
            _crashAfterVerificationNumber = crashAfterVerificationNumber;
            _crashOnTemporaryVerification = crashOnTemporaryVerification;
            _failWriteProbe = failWriteProbe;
            _availableFreeSpace = availableFreeSpace;
        }

        public int ProbeCalls { get; private set; }

        public int CreateDirectoryCalls { get; private set; }

        public int AvailableSpaceChecks { get; private set; }

        public int MoveCalls => _moves;

        public int DeletedFiles { get; private set; }

        public int DeletedSources { get; private set; }

        public void DeleteVerifiedSource(string path)
        {
            if (_failSourceDelete)
            {
                throw new UnauthorizedAccessException("Injected source delete failure.");
            }

            File.Delete(path);
            DeletedSources++;
            if (_crashAfterSourceDelete)
            {
                throw new SimulatedProcessCrashException();
            }
        }

        public void DeleteFile(string path)
        {
            File.Delete(path);
            DeletedFiles++;
            if (_crashAfterFileDelete)
            {
                throw new SimulatedProcessCrashException();
            }
        }

        public bool DeleteEmptyDirectory(string path)
        {
            if (!Directory.Exists(path) || Directory.GetFileSystemEntries(path).Length > 0)
            {
                return false;
            }

            Directory.Delete(path);
            if (_crashAfterDirectoryDelete)
            {
                throw new SimulatedProcessCrashException();
            }

            return true;
        }

        public void CreateDirectory(string path)
        {
            CreateDirectoryCalls++;
            Directory.CreateDirectory(path);
            if (_crashAfterDirectoryCreate)
            {
                throw new SimulatedProcessCrashException();
            }
        }

        public void ProbeWriteAccess(string directoryPath)
        {
            ProbeCalls++;
            if (_failWriteProbe)
            {
                throw new UnauthorizedAccessException("Injected destination permission failure.");
            }
        }

        public long GetAvailableFreeSpace(string directoryPath)
        {
            AvailableSpaceChecks++;
            return _availableFreeSpace;
        }

        public void AfterFileVerified(string path)
        {
            _verifications++;
            if (_verifications == _crashAfterVerificationNumber
                || (_crashOnTemporaryVerification && Path.GetFileName(path).Contains(".jumpstart-tmp-", StringComparison.Ordinal)))
            {
                throw new SimulatedProcessCrashException();
            }
        }

        public void MoveFile(string sourcePath, string destinationPath)
        {
            _moves++;
            if (_moves == _failOnMove)
            {
                if (_mutatePathOnFailure is not null)
                {
                    File.WriteAllText(_mutatePathOnFailure, _mutationContent);
                }

                if (_createPathOnFailure is not null)
                {
                    File.WriteAllText(_createPathOnFailure, _mutationContent);
                }

                throw new IOException("Injected filesystem failure.");
            }

            if (_forceCrossVolumeForMediaFiles && !sourcePath.Contains(".jumpstart-tmp-", StringComparison.Ordinal))
            {
                throw new CrossDeviceFileMoveException("Injected cross-volume move.", new IOException("Cross device."));
            }

            File.Move(sourcePath, destinationPath, overwrite: false);
            if (_moves == _crashAfterSuccessfulMove)
            {
                throw new SimulatedProcessCrashException();
            }
        }
    }

    private sealed class FaultingOperationJournal : IOperationJournal
    {
        private readonly IOperationJournal _inner;
        private readonly bool _crashAfterBegin;
        private readonly int? _stepSequence;
        private readonly OperationStepState? _stepState;
        private readonly OperationState? _operationState;
        private bool _hasCrashed;

        public FaultingOperationJournal(
            IOperationJournal inner,
            bool crashAfterBegin = false,
            int? stepSequence = null,
            OperationStepState? stepState = null,
            OperationState? operationState = null)
        {
            _inner = inner;
            _crashAfterBegin = crashAfterBegin;
            _stepSequence = stepSequence;
            _stepState = stepState;
            _operationState = operationState;
        }

        public Guid? OperationId { get; private set; }

        public async Task BeginAsync(Guid operationId, OperationRoots roots, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
        {
            await _inner.BeginAsync(operationId, roots, steps, cancellationToken);
            OperationId = operationId;
            if (_crashAfterBegin)
            {
                Crash();
            }
        }

        public Task SaveUserDataSnapshotAsync(Guid operationId, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
            => _inner.SaveUserDataSnapshotAsync(operationId, userData, cancellationToken);

        public async Task UpdateStepAsync(Guid operationId, int sequence, OperationStepState state, long? size, long? lastWriteTicks, string? sha256, bool sourceRetained, bool directoryCreated, CancellationToken cancellationToken)
        {
            await _inner.UpdateStepAsync(operationId, sequence, state, size, lastWriteTicks, sha256, sourceRetained, directoryCreated, cancellationToken);
            if (sequence == _stepSequence && state == _stepState)
            {
                Crash();
            }
        }

        public async Task UpdateOperationAsync(Guid operationId, OperationState state, string? errorMessage, CancellationToken cancellationToken)
        {
            await _inner.UpdateOperationAsync(operationId, state, errorMessage, cancellationToken);
            if (state == _operationState)
            {
                Crash();
            }
        }

        public Task<JournaledOperation?> GetAsync(Guid operationId, CancellationToken cancellationToken)
            => _inner.GetAsync(operationId, cancellationToken);

        public Task<IReadOnlyList<Guid>> GetInProgressIdsAsync(CancellationToken cancellationToken)
            => _inner.GetInProgressIdsAsync(cancellationToken);

        public Task<IReadOnlyList<Guid>> GetSyncPendingIdsAsync(CancellationToken cancellationToken)
            => _inner.GetSyncPendingIdsAsync(cancellationToken);

        public Task SetUserDataRestorePathAsync(Guid operationId, string? path, CancellationToken cancellationToken)
            => _inner.SetUserDataRestorePathAsync(operationId, path, cancellationToken);

        public Task<IReadOnlyList<Guid>> GetUserDataRestoreIdsAsync(CancellationToken cancellationToken)
            => _inner.GetUserDataRestoreIdsAsync(cancellationToken);

        public Task<IReadOnlyList<OperationHistoryEntry>> GetHistoryAsync(OperationHistoryQuery query, CancellationToken cancellationToken)
            => _inner.GetHistoryAsync(query, cancellationToken);

        private void Crash()
        {
            if (_hasCrashed)
            {
                return;
            }

            _hasCrashed = true;
            throw new SimulatedProcessCrashException();
        }
    }

    private sealed class FakeFileLibrarySynchronizer : IFileLibrarySynchronizer
    {
        private readonly Queue<bool> _results;

        public FakeFileLibrarySynchronizer(params bool[] results)
        {
            _results = new Queue<bool>(results.Length == 0 ? new[] { true } : results);
        }

        public IReadOnlyList<UserDataSnapshot> UserDataToCapture { get; set; } = [];

        public bool FailCapture { get; init; }

        public List<string> CapturedPaths { get; } = [];

        public IReadOnlyList<UserDataSnapshot> LastUserData { get; private set; } = [];

        public IReadOnlyList<UserDataSnapshot> CaptureUserData(string mediaPath)
        {
            CapturedPaths.Add(mediaPath);
            if (FailCapture)
            {
                throw new UserDataSnapshotException();
            }

            return UserDataToCapture;
        }

        public int BeginCalls { get; private set; }

        public int CompleteCalls { get; private set; }

        public string? LastPrimaryDestination { get; private set; }

        public IReadOnlyList<PlanStep> LastSteps { get; private set; } = [];

        public bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps)
        {
            BeginCalls++;
            LastSteps = steps;
            return true;
        }

        public Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
        {
            CompleteCalls++;
            LastUserData = userData;
            LastSteps = steps;
            LastPrimaryDestination = primaryDestination;
            return Task.FromResult(_results.Count == 0 || _results.Dequeue());
        }
    }

}
