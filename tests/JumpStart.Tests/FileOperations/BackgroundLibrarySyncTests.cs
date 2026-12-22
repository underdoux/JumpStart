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

/// <summary>
/// A move or an undo answers once the files are verified, not when Jellyfin has found them: Jellyfin can take minutes,
/// so the watch-data restore goes on in the background and the journal records how it ended.
/// </summary>
public sealed class BackgroundLibrarySyncTests : IDisposable
{
    private static readonly TimeSpan _waitLimit = TimeSpan.FromSeconds(10);
    private readonly TempDirectory _temp = new();
    private readonly GatedSynchronizer _synchronizer = new();
    private JumpStartDatabase? _database;
    private SafeFileOperationService? _service;

    public void Dispose()
    {
        _synchronizer.ReleaseAll(true);
        _service?.Dispose();
        _database?.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task SlowJellyfin_MoveAnswersFirst_AndCompletesInTheBackground()
    {
        var (service, journal, plan, item, destination) = await CreateAsync();
        var gate = _synchronizer.GateNextCall();

        var result = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);

        Assert.Equal(OperationState.SyncPending, result.State);
        Assert.Contains("follows by itself", result.ErrorMessage, StringComparison.Ordinal);
        Assert.True(File.Exists(destination));
        Assert.Equal(OperationState.SyncPending, (await journal.GetAsync(result.OperationId, CancellationToken.None))!.State);

        gate.SetResult(true);
        await WaitForStateAsync(journal, result.OperationId, OperationState.Completed);
        await WaitUntilAsync(() => service.BackgroundSyncCount == 0);
        Assert.Null((await journal.GetAsync(result.OperationId, CancellationToken.None))!.ErrorMessage);
    }

    [Fact]
    public async Task SlowJellyfin_ThatNeverFindsTheFile_LeavesTheMoveForTheStartupRetry()
    {
        var (service, journal, plan, item, _) = await CreateAsync();
        var gate = _synchronizer.GateNextCall();

        var result = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);
        gate.SetResult(false);

        await WaitUntilAsync(() => service.BackgroundSyncCount == 0);
        var operation = await journal.GetAsync(result.OperationId, CancellationToken.None);
        Assert.Equal(OperationState.SyncPending, operation!.State);
        Assert.Contains("retried on the next server start", operation.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UndoWhileTheRestoreRuns_StopsTheRestore_AndKeepsTheUndo()
    {
        var (service, journal, plan, item, destination) = await CreateAsync();
        var gate = _synchronizer.GateNextCall();
        var moved = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);
        Assert.Equal(OperationState.SyncPending, moved.State);

        var undone = await service.RollbackCompletedOperationAsync(moved.OperationId, CancellationToken.None);

        Assert.Equal(OperationState.RolledBack, undone.State);
        Assert.True(gate.Task.IsCanceled);
        Assert.True(File.Exists(item.SourcePath));
        Assert.False(File.Exists(destination));
        await WaitUntilAsync(() => service.BackgroundSyncCount == 0);
        Assert.Equal(OperationState.RolledBack, (await journal.GetAsync(moved.OperationId, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task SlowJellyfinAfterAnUndo_UndoAnswersFirst_AndANewMoveWaitsForTheWatchData()
    {
        var (service, journal, plan, item, _) = await CreateAsync();
        var moved = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);
        Assert.Equal(OperationState.Completed, moved.State);
        var undoGate = _synchronizer.GateNextCall();

        var undone = await service.RollbackCompletedOperationAsync(moved.OperationId, CancellationToken.None);

        Assert.Equal(OperationState.RolledBack, undone.State);
        Assert.Equal(1, service.BackgroundSyncCount);

        // Moving the file again must read its watch data only after the undo's restore reached it.
        var again = CreateItem(item.SourcePath, item.DestinationPath!);
        var capturesBefore = _synchronizer.Captures;
        var moveAgain = service.ExecuteAsync(CreatePlan(plan.RootPath, again), again, approved: true, CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        Assert.Equal(capturesBefore, _synchronizer.Captures);
        Assert.False(moveAgain.IsCompleted);

        undoGate.SetResult(true);
        var result = await moveAgain.WaitAsync(_waitLimit, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.Equal(capturesBefore + 1, _synchronizer.Captures);
        Assert.Equal(OperationState.RolledBack, (await journal.GetAsync(moved.OperationId, CancellationToken.None))!.State);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow + _waitLimit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "The background synchronization did not finish in time.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static async Task WaitForStateAsync(SqliteOperationJournal journal, Guid operationId, OperationState state)
    {
        var until = DateTime.UtcNow + _waitLimit;
        while ((await journal.GetAsync(operationId, CancellationToken.None))!.State != state)
        {
            Assert.True(DateTime.UtcNow < until, $"The operation did not reach {state} in time.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static PlanItem CreateItem(string source, string destination)
    {
        var info = new FileInfo(source);
        return new PlanItem
        {
            SourcePath = source,
            DestinationPath = destination,
            Class = MediaClass.Movie,
            Status = PlanItemStatus.Ready,
            Steps =
            [
                new PlanStep(PlanStepKind.CreateDirectory, null, Path.GetDirectoryName(destination)!),
                new PlanStep(PlanStepKind.MoveFile, source, destination)
                {
                    ExpectedSourceSize = info.Length,
                    ExpectedSourceLastWriteTicks = info.LastWriteTimeUtc.Ticks,
                },
            ],
        };
    }

    private static OrganizationPlan CreatePlan(string root, PlanItem item) => new()
    {
        Id = Guid.NewGuid(),
        RootKind = OrganizerRootKind.Movies,
        RootPath = root,
        CreatedAt = DateTimeOffset.UtcNow,
        Items = [item],
    };

    private async Task<(SafeFileOperationService Service, SqliteOperationJournal Journal, OrganizationPlan Plan, PlanItem Item, string Destination)> CreateAsync()
    {
        var root = _temp.Combine("movies");
        Directory.CreateDirectory(Path.Combine(root, "inbox"));
        var source = Path.Combine(root, "inbox", "Arrival_final.mkv");
        var destination = Path.Combine(root, "organized", "Arrival (2016)", "Arrival (2016).mkv");
        await File.WriteAllTextAsync(source, "video");

        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await _database.InitializeAsync(CancellationToken.None);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        var settings = new PluginConfiguration { MoviesRootPath = root, DryRun = false };
        _service = new SafeFileOperationService(journal, new FakeConfigurationAccessor(settings), new NoOpFileOperationGateway(), _synchronizer)
        {
            LibrarySyncGrace = TimeSpan.FromMilliseconds(100),
        };
        var item = CreateItem(source, destination);
        return (_service, journal, CreatePlan(root, item), item, destination);
    }

    /// <summary>A Jellyfin stand-in whose next completion report waits until the test releases it.</summary>
    private sealed class GatedSynchronizer : IFileLibrarySynchronizer
    {
        private readonly Queue<TaskCompletionSource<bool>> _gates = new();
        private readonly List<TaskCompletionSource<bool>> _all = [];
        private int _captures;

        public int Captures => Volatile.Read(ref _captures);

        public TaskCompletionSource<bool> GateNextCall()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gates)
            {
                _gates.Enqueue(gate);
                _all.Add(gate);
            }

            return gate;
        }

        public void ReleaseAll(bool result)
        {
            lock (_gates)
            {
                _all.ForEach(gate => gate.TrySetResult(result));
            }
        }

        public IReadOnlyList<UserDataSnapshot> CaptureUserData(string mediaPath)
        {
            Interlocked.Increment(ref _captures);
            return [];
        }

        public bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps) => true;

        public async Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
        {
            TaskCompletionSource<bool>? gate;
            lock (_gates)
            {
                _gates.TryDequeue(out gate);
            }

            if (gate is null)
            {
                return true;
            }

            await using (cancellationToken.Register(() => gate.TrySetCanceled(cancellationToken)))
            {
                return await gate.Task.ConfigureAwait(false);
            }
        }
    }
}
