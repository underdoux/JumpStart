using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

public sealed class InterruptedRollbackRecoveryTests : IDisposable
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
    public async Task CrashDuringManualRollback_RecoveryProvesRestoredStepsAndKeepsRollingBack()
    {
        var (service, journal, source, destination, sidecar, sidecarDestination) = await CreateCompletedOperationAsync();
        var operationId = GetSingleOperationId(journal);
        var interruptingService = new SafeFileOperationService(
            new CrashOnSecondStepJournal(journal, OperationStepState.Reverted, operationId),
            new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root(_temp), DryRun = false }),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(
            () => interruptingService.RollbackCompletedOperationAsync(operationId, TestContext.Current.CancellationToken));

        // The sidecar step (sequence 2) was already reverted before the simulated crash.
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(sidecarDestination));
        Assert.True(File.Exists(destination));

        var recovery = new OperationRecoveryService(journal, service, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        // The video step has no provable outcome (destination present, source absent), so the operation stays RollingBack.
        Assert.Equal(OperationState.RollingBack, operation.State);
        Assert.Equal(OperationStepState.Reverted, operation.Steps[2].State);
        Assert.Equal(OperationStepState.Started, operation.Steps[1].State);
        Assert.Equal("video", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task ApprovedRetryAfterInterruptedRollback_FinishesTheRestore()
    {
        var (service, journal, source, destination, sidecar, sidecarDestination) = await CreateCompletedOperationAsync();
        var operationId = GetSingleOperationId(journal);
        var settings = new PluginConfiguration { MoviesRootPath = Root(_temp), DryRun = false };
        var interruptingService = new SafeFileOperationService(
            new CrashOnSecondStepJournal(journal, OperationStepState.Reverted, operationId),
            new FixedConfiguration(settings),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(
            () => interruptingService.RollbackCompletedOperationAsync(operationId, TestContext.Current.CancellationToken));

        var retry = new SafeFileOperationService(journal, new FixedConfiguration(settings), new NoOpFileOperationGateway());
        var result = await retry.RollbackCompletedOperationAsync(operationId, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("subtitle", await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(sidecarDestination));
        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.RolledBack, operation.State);
    }

    [Fact]
    public async Task RecoveryRollingBack_WhenRootChanged_MarksNeedsAttentionWithoutChangingFiles()
    {
        var (service, journal, source, destination, sidecar, sidecarDestination) = await CreateCompletedOperationAsync();
        var operationId = GetSingleOperationId(journal);
        var interruptingService = new SafeFileOperationService(
            new CrashOnOperationStateJournal(journal, OperationState.RollingBack, operationId),
            new FixedConfiguration(new PluginConfiguration { MoviesRootPath = Root(_temp), DryRun = false }),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<SimulatedProcessCrashException>(
            () => interruptingService.RollbackCompletedOperationAsync(operationId, TestContext.Current.CancellationToken));

        Assert.Equal(OperationState.RollingBack, (await journal.GetAsync(operationId, TestContext.Current.CancellationToken))!.State);

        var changedRootService = new SafeFileOperationService(
            journal,
            new FixedConfiguration(new PluginConfiguration { MoviesRootPath = _temp.Combine("other-root"), DryRun = false }),
            new NoOpFileOperationGateway());
        var recovery = new OperationRecoveryService(journal, changedRootService, NullLogger<OperationRecoveryService>.Instance);
        await recovery.RecoverInterruptedAsync(TestContext.Current.CancellationToken);

        var operation = await journal.GetAsync(operationId, TestContext.Current.CancellationToken);
        Assert.NotNull(operation);
        Assert.Equal(OperationState.NeedsAttention, operation.State);
        Assert.True(File.Exists(destination));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task RollingBackState_IsNotEligibleForLibrarySyncRetry()
    {
        var (service, journal, _, _, _, _) = await CreateCompletedOperationAsync();
        var operationId = GetSingleOperationId(journal);

        await journal.UpdateOperationAsync(operationId, OperationState.RollingBack, null, TestContext.Current.CancellationToken);

        // The retry pass only completes SyncPending operations; a RollingBack operation must stay untouched.
        await service.RetryLibrarySynchronizationAsync(operationId, TestContext.Current.CancellationToken);
        Assert.Equal(OperationState.RollingBack, (await journal.GetAsync(operationId, TestContext.Current.CancellationToken))!.State);
        Assert.Equal("video", await File.ReadAllTextAsync(await destinationOf(journal, operationId), TestContext.Current.CancellationToken));
    }

    private static async Task<string> destinationOf(SqliteOperationJournal journal, Guid operationId)
    {
        var operation = (await journal.GetAsync(operationId, TestContext.Current.CancellationToken))!;
        return operation.Steps.First(step => step.Kind == PlanStepKind.MoveFile).DestinationPath;
    }

    private static string Root(TempDirectory temp) => temp.Combine("movies");

    private static Guid GetSingleOperationId(SqliteOperationJournal journal)
        => Assert.Single(journal.GetHistoryAsync(new OperationHistoryQuery(), TestContext.Current.CancellationToken).GetAwaiter().GetResult()).Id;

    private async Task<(SafeFileOperationService Service, SqliteOperationJournal Journal, string Source, string Destination, string Sidecar, string SidecarDestination)> CreateCompletedOperationAsync()
    {
        var root = Root(_temp);
        var sourceFolder = Path.Combine(root, "inbox");
        Directory.CreateDirectory(sourceFolder);
        var source = Path.Combine(sourceFolder, "Arrival_final.mkv");
        var destination = Path.Combine(root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        var sidecar = Path.Combine(sourceFolder, "Arrival.en.srt");
        var sidecarDestination = Path.Combine(Path.GetDirectoryName(destination)!, "Arrival (2016).en.srt");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(sidecar, "subtitle", TestContext.Current.CancellationToken);

        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await _database.InitializeAsync(TestContext.Current.CancellationToken);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        var service = new SafeFileOperationService(journal, new FixedConfiguration(new PluginConfiguration { MoviesRootPath = root, DryRun = false }), new NoOpFileOperationGateway());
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
                new PlanStep(PlanStepKind.MoveFile, sidecar, sidecarDestination),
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

        var result = await service.ExecuteAsync(plan, item, approved: true, TestContext.Current.CancellationToken);
        Assert.Equal(OperationState.Completed, result.State);
        Assert.False(File.Exists(source));
        Assert.True(File.Exists(destination));
        return (service, journal, source, destination, sidecar, sidecarDestination);
    }

    private sealed class FixedConfiguration : IPluginConfigurationAccessor
    {
        public FixedConfiguration(PluginConfiguration current) => Current = current;

        public PluginConfiguration Current { get; }
    }

    /// <summary>Crashes the process after the Nth step commit, simulating a restart mid-rollback.</summary>
    private sealed class CrashOnSecondStepJournal : IOperationJournal
    {
        private readonly SqliteOperationJournal _inner;
        private readonly OperationStepState _crashAfterState;
        private readonly Guid _operationId;

        public CrashOnSecondStepJournal(SqliteOperationJournal inner, OperationStepState crashAfterState, Guid operationId)
        {
            _inner = inner;
            _crashAfterState = crashAfterState;
            _operationId = operationId;
        }

        public async Task BeginAsync(Guid operationId, OperationRoots roots, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
            => await _inner.BeginAsync(operationId, roots, steps, cancellationToken).ConfigureAwait(false);

        public Task SaveUserDataSnapshotAsync(Guid operationId, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
            => _inner.SaveUserDataSnapshotAsync(operationId, userData, cancellationToken);

        public async Task UpdateStepAsync(Guid operationId, int sequence, OperationStepState state, long? size, long? lastWriteTicks, string? sha256, bool sourceRetained, bool directoryCreated, CancellationToken cancellationToken)
        {
            await _inner.UpdateStepAsync(operationId, sequence, state, size, lastWriteTicks, sha256, sourceRetained, directoryCreated, cancellationToken).ConfigureAwait(false);
            if (operationId == _operationId && state == _crashAfterState && sequence == 2)
            {
                throw new SimulatedProcessCrashException();
            }
        }

        public Task UpdateOperationAsync(Guid operationId, OperationState state, string? errorMessage, CancellationToken cancellationToken)
            => _inner.UpdateOperationAsync(operationId, state, errorMessage, cancellationToken);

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
    }

    /// <summary>Crashes right after the operation state is committed as the given state.</summary>
    private sealed class CrashOnOperationStateJournal : IOperationJournal
    {
        private readonly SqliteOperationJournal _inner;
        private readonly OperationState _crashAfterState;
        private readonly Guid _operationId;

        public CrashOnOperationStateJournal(SqliteOperationJournal inner, OperationState crashAfterState, Guid operationId)
        {
            _inner = inner;
            _crashAfterState = crashAfterState;
            _operationId = operationId;
        }

        public Task BeginAsync(Guid operationId, OperationRoots roots, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
            => _inner.BeginAsync(operationId, roots, steps, cancellationToken);

        public Task SaveUserDataSnapshotAsync(Guid operationId, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
            => _inner.SaveUserDataSnapshotAsync(operationId, userData, cancellationToken);

        public Task UpdateStepAsync(Guid operationId, int sequence, OperationStepState state, long? size, long? lastWriteTicks, string? sha256, bool sourceRetained, bool directoryCreated, CancellationToken cancellationToken)
            => _inner.UpdateStepAsync(operationId, sequence, state, size, lastWriteTicks, sha256, sourceRetained, directoryCreated, cancellationToken);

        public async Task UpdateOperationAsync(Guid operationId, OperationState state, string? errorMessage, CancellationToken cancellationToken)
        {
            await _inner.UpdateOperationAsync(operationId, state, errorMessage, cancellationToken).ConfigureAwait(false);
            if (operationId == _operationId && state == _crashAfterState)
            {
                throw new SimulatedProcessCrashException();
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
    }
}
