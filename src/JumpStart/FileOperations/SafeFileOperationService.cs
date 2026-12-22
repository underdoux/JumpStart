using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Storage;

namespace JumpStart.FileOperations;

/// <summary>Executes an explicitly approved plan with write-ahead journaling, collision checks and rollback.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.OrderingRules", "SA1204:Static elements should appear before instance elements", Justification = "Execution paths are grouped before the private validation helpers.")]
public sealed class SafeFileOperationService : IDisposable
{
    private const int BufferSize = 1024 * 1024;
    private const long MinimumCrossVolumeSpaceMargin = 100L * 1024 * 1024;
    private const string SyncRetriedMessage = "The filesystem operation is verified, but Jellyfin has not confirmed the destination item. Synchronization will be retried on the next server start.";

    private const string SyncInBackgroundMessage = "Moved and verified. Jellyfin is still finding the file at its new place; its watch data follows by itself, and History shows when it is done.";
    private readonly IOperationJournal _journal;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly IFileOperationGateway _fileOperations;
    private readonly IFileLibrarySynchronizer _librarySynchronizer;
    private readonly PlanRegistry _planRegistry;
    private readonly SemaphoreSlim _singleWriter = new(1, 1);
    private readonly ConcurrentDictionary<Guid, BackgroundSync> _backgroundSyncs = new();

    /// <summary>Initializes a new instance of the <see cref="SafeFileOperationService"/> class.</summary>
    /// <param name="journal">The durable operation journal.</param>
    /// <param name="configuration">The current plugin settings.</param>
    /// <param name="librarySynchronizer">The Jellyfin library notification and rediscovery service.</param>
    /// <param name="planRegistry">The registry shared with the API, which holds the plans people approve items from.</param>
    public SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileLibrarySynchronizer librarySynchronizer, PlanRegistry planRegistry)
        : this(journal, configuration, new PhysicalFileOperationGateway(), librarySynchronizer, planRegistry)
    {
    }

    internal SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileOperationGateway fileOperations)
        : this(journal, configuration, fileOperations, new NoOpFileLibrarySynchronizer(), new PlanRegistry())
    {
    }

    internal SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileOperationGateway fileOperations, PlanRegistry planRegistry)
        : this(journal, configuration, fileOperations, new NoOpFileLibrarySynchronizer(), planRegistry)
    {
    }

    internal SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileOperationGateway fileOperations, IFileLibrarySynchronizer librarySynchronizer)
        : this(journal, configuration, fileOperations, librarySynchronizer, new PlanRegistry())
    {
    }

    internal SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileOperationGateway fileOperations, IFileLibrarySynchronizer librarySynchronizer, PlanRegistry planRegistry)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _fileOperations = fileOperations ?? throw new ArgumentNullException(nameof(fileOperations));
        _librarySynchronizer = librarySynchronizer ?? throw new ArgumentNullException(nameof(librarySynchronizer));
        _planRegistry = planRegistry ?? throw new ArgumentNullException(nameof(planRegistry));
    }

    /// <summary>
    /// Gets or sets how long a move or an undo waits for Jellyfin to find the file before the request returns. Jellyfin
    /// can take minutes; past this point the watch-data restore goes on in the background and History shows the result.
    /// </summary>
    internal TimeSpan LibrarySyncGrace { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets how many library synchronizations are still running in the background.</summary>
    internal int BackgroundSyncCount => _backgroundSyncs.Count;

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var sync in _backgroundSyncs.Values)
        {
            sync.Cancel();
        }

        _singleWriter.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Executes a plan item after checking the saved root, dry-run setting, and explicit approval.</summary>
    /// <param name="plan">The read-only plan shown to the user.</param>
    /// <param name="item">The plan item selected for execution.</param>
    /// <param name="approved">Whether a user explicitly approved this item.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The durable final state of the operation.</returns>
    public async Task<OperationExecutionResult> ExecuteAsync(OrganizationPlan plan, PlanItem item, bool approved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(item);
        if (!plan.Items.Contains(item))
        {
            throw new InvalidOperationException("The selected item is not part of the approved plan.");
        }

        if (!approved)
        {
            throw new InvalidOperationException("The file operation has not been explicitly approved.");
        }

        var settings = _configuration.Current;
        if (!settings.EnableManualOrganization)
        {
            throw new InvalidOperationException("Manual organization is disabled.");
        }

        if (settings.DryRun)
        {
            throw new InvalidOperationException("Dry run is enabled; no filesystem changes are allowed.");
        }

        if (item.Status is not (PlanItemStatus.Ready or PlanItemStatus.RequiresReview) || item.Steps.Count == 0)
        {
            throw new InvalidOperationException("Only an actionable plan item can be executed.");
        }

        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExecuteCoreAsync(plan, item, settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    /// <summary>
    /// Executes the item of a stored plan looked up by plan id and source path, after the same safety checks as
    /// <see cref="ExecuteAsync"/>: explicit approval, manual organization enabled, dry run off, and a plan item
    /// that is actionable. The plan itself is revalidated against the current configuration and filesystem.
    /// </summary>
    /// <param name="planId">The identifier of a recently generated plan.</param>
    /// <param name="sourcePath">The item's source path inside that plan.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation result.</returns>
    /// <exception cref="KeyNotFoundException">The plan or item is unknown (newer plans replaced it).</exception>
    /// <exception cref="InvalidOperationException">Approval or safety conditions are not satisfied.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The plan comes from the plugin's own plan registry; every path is re-validated against the configured root before any filesystem access.")]
    public async Task<OperationExecutionResult> ExecutePlannedItemAsync(Guid planId, string sourcePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var plan = await _planRegistry.GetAsync(planId, cancellationToken).ConfigureAwait(false) ?? throw new KeyNotFoundException("The plan has expired; generate a new plan.");
        var item = plan.Items.FirstOrDefault(candidate => string.Equals(candidate.SourcePath, sourcePath, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException("The item is not part of the stored plan.");
        var result = await ExecuteAsync(plan, item, approved: true, cancellationToken).ConfigureAwait(false);
        if (result.State is OperationState.Completed or OperationState.SyncPending)
        {
            // The files are moved and verified: opening the plan again shows only what is still to do.
            await _planRegistry.RemoveItemAsync(planId, sourcePath, CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Moves the files of a finished operation back to their original paths after verifying every destination
    /// against its journaled fingerprint. Never overwrites: an occupied original path leaves the operation untouched.
    /// </summary>
    /// <param name="operationId">The journaled operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resulting operation state: <see cref="OperationState.RolledBack"/> on success, or
    /// <see cref="OperationState.NeedsAttention"/> when a step could not be verified or reverted.</returns>
    /// <exception cref="KeyNotFoundException">The operation does not exist.</exception>
    /// <exception cref="InvalidOperationException">The operation is not in a rollback-eligible state, its root is no
    /// longer configured, or approval is not currently enabled for manual organization.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Every path comes from the internal write-ahead journal, is confined to a configured root, and is re-validated by ValidateStep before any filesystem access.")]
    public async Task<OperationExecutionResult> RollbackCompletedOperationAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // A move whose watch data is still being restored in the background: stop that first. It cannot change
            // the journal while this lock is held, and the undo carries the journaled watch data back itself.
            await StopBackgroundSyncAsync(operationId).ConfigureAwait(false);
            var settings = _configuration.Current;
            var operation = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException("The operation does not exist.");
            if (operation.State is not (OperationState.Completed or OperationState.SyncPending or OperationState.RollingBack))
            {
                throw new InvalidOperationException($"An operation in state {operation.State} cannot be rolled back.");
            }

            if (ConfiguredRoots(settings, operation) is not OperationRoots roots)
            {
                throw new InvalidOperationException("The operation's root is no longer a configured root; inspect its files manually.");
            }

            if (!settings.EnableManualOrganization)
            {
                throw new InvalidOperationException("Manual organization is disabled.");
            }

            if (settings.DryRun)
            {
                throw new InvalidOperationException("Dry run is enabled; no filesystem changes are allowed.");
            }

            // A retry after an interrupted rollback: finish restoring, then roll back any step still untouched.
            if (operation.State == OperationState.RollingBack)
            {
                return await ResumeInterruptedRollbackAsync(operationId, operation, settings, cancellationToken).ConfigureAwait(false);
            }

            // Refuse when any journaled step still needs outcome reconciliation or attention.
            if (operation.Steps.Any(step => step.State is OperationStepState.Started or OperationStepState.Pending or OperationStepState.Failed))
            {
                throw new InvalidOperationException("The operation has steps that were never verified; inspect its journal and files manually.");
            }

            // Read the watch data recorded since the move, so it can follow the file back to its original path.
            var primaryMove = operation.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
            var rollbackUserData = primaryMove is null ? [] : CaptureUserDataForRollback(primaryMove.DestinationPath, operation.UserData);
            await _journal.SaveUserDataSnapshotAsync(operationId, rollbackUserData, cancellationToken).ConfigureAwait(false);

            // Persist the rollback intent before touching any file so a crash here is recoverable.
            await _journal.UpdateOperationAsync(operationId, OperationState.RollingBack, null, cancellationToken).ConfigureAwait(false);

            var applied = new List<AppliedStep>();
            foreach (var stepRecord in operation.Steps)
            {
                var step = ToPlanStep(stepRecord);
                ValidateStep(roots, step);
                var destinationExists = step.Kind == PlanStepKind.MoveFile
                    ? File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath)
                    : Directory.Exists(step.DestinationPath);
                if (destinationExists)
                {
                    await _journal.UpdateStepAsync(
                        operationId,
                        stepRecord.Sequence,
                        OperationStepState.Started,
                        stepRecord.SourceSize,
                        stepRecord.SourceLastWriteTicks,
                        stepRecord.Sha256,
                        stepRecord.SourceRetained,
                        stepRecord.DirectoryCreated,
                        cancellationToken).ConfigureAwait(false);
                    applied.Add(new AppliedStep(stepRecord.Sequence, step, stepRecord.SourceRetained, stepRecord.DirectoryCreated ? [step.DestinationPath] : []));
                }
                else if (stepRecord.DirectoryCreated && stepRecord.State == OperationStepState.Done)
                {
                    applied.Add(new AppliedStep(stepRecord.Sequence, step, false, [step.DestinationPath]));
                }
            }

            var rolledBack = await RollBackAppliedAsync(operationId, roots, applied).ConfigureAwait(false);
            var finalState = rolledBack ? OperationState.RolledBack : OperationState.NeedsAttention;
            var message = rolledBack
                ? "The operation was rolled back after explicit approval; every file passed its fingerprint verification."
                : "The rollback could not verify or revert every file. Nothing was overwritten; inspect the operation manually.";
            await _journal.UpdateOperationAsync(operationId, finalState, message, cancellationToken).ConfigureAwait(false);

            await ReportRollbackWithinGraceAsync(operationId, operation, rolledBack, rollbackUserData).ConfigureAwait(false);
            return new OperationExecutionResult { OperationId = operationId, State = finalState, ErrorMessage = rolledBack ? null : message };
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    internal async Task ReconcileInterruptedOperationAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var operation = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false);
            if (operation is null)
            {
                return;
            }

            if (operation.State == OperationState.RollingBack)
            {
                await ReconcileInterruptedRollbackAsync(operationId, operation, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (operation.State != OperationState.Executing)
            {
                return;
            }

            if (ConfiguredRoots(_configuration.Current, operation) is not OperationRoots roots)
            {
                await _journal.UpdateOperationAsync(
                    operationId,
                    OperationState.NeedsAttention,
                    "The configured root changed while this operation was interrupted. Inspect its journal and files manually.",
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            var reconciledSteps = 0;
            var removedStagingFiles = 0;
            foreach (var stepRecord in operation.Steps)
            {
                if (stepRecord.State == OperationStepState.Started && stepRecord.Kind == PlanStepKind.CreateDirectory)
                {
                    // The folder either exists (the step happened; the Started record carries whether this operation
                    // created it) or it does not (the step never happened). Nothing on disk is changed here.
                    try
                    {
                        ValidateStep(roots, ToPlanStep(stepRecord));
                        var exists = Directory.Exists(stepRecord.DestinationPath);
                        await _journal.UpdateStepAsync(
                            operationId,
                            stepRecord.Sequence,
                            exists ? OperationStepState.Done : OperationStepState.Failed,
                            null,
                            null,
                            null,
                            false,
                            exists && stepRecord.DirectoryCreated,
                            cancellationToken).ConfigureAwait(false);
                        reconciledSteps++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException or SecurityException)
                    {
                        // Keep the step Started; the operation is marked NeedsAttention below.
                    }

                    continue;
                }

                if (stepRecord.State != OperationStepState.Started || stepRecord.Kind != PlanStepKind.MoveFile)
                {
                    continue;
                }

                if (stepRecord.SourcePath is null || stepRecord.SourceSize is null || stepRecord.Sha256 is null)
                {
                    continue;
                }

                var step = new PlanStep(stepRecord.Kind, stepRecord.SourcePath, stepRecord.DestinationPath);
                try
                {
                    ValidateStep(roots, step);
                    var temporaryPath = TemporaryPath(step.DestinationPath, operationId, stepRecord.Sequence);
                    if (PathValidator.CheckInside(roots.Destination, temporaryPath) is not null)
                    {
                        continue;
                    }

                    if (File.Exists(temporaryPath) || Directory.Exists(temporaryPath))
                    {
                        // Jump Start's own staging file (partial or complete) is removed only when it was never
                        // published, it is a plain file, and the source still matches its journaled fingerprint, so
                        // the step provably never applied. Anything else stays untouched for manual inspection.
                        var staged = new FileInfo(temporaryPath);
                        var destinationOccupied = File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath);
                        if (staged.Exists
                            && staged.LinkTarget is null
                            && !destinationOccupied
                            && await MatchesJournalFingerprintAsync(step.SourcePath!, stepRecord, cancellationToken).ConfigureAwait(false))
                        {
                            _fileOperations.DeleteFile(temporaryPath);
                            await _journal.UpdateStepAsync(
                                operationId,
                                stepRecord.Sequence,
                                OperationStepState.Failed,
                                stepRecord.SourceSize,
                                stepRecord.SourceLastWriteTicks,
                                stepRecord.Sha256,
                                false,
                                false,
                                cancellationToken).ConfigureAwait(false);
                            removedStagingFiles++;
                            reconciledSteps++;
                        }

                        continue;
                    }

                    var sourceExists = File.Exists(step.SourcePath) || Directory.Exists(step.SourcePath);
                    var destinationExists = File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath);
                    var sourceMatches = File.Exists(step.SourcePath)
                        && await MatchesJournalFingerprintAsync(step.SourcePath, stepRecord, cancellationToken).ConfigureAwait(false);
                    var destinationMatches = File.Exists(step.DestinationPath)
                        && await MatchesJournalFingerprintAsync(step.DestinationPath, stepRecord, cancellationToken).ConfigureAwait(false);

                    if (sourceMatches && !destinationExists)
                    {
                        await _journal.UpdateStepAsync(
                            operationId,
                            stepRecord.Sequence,
                            OperationStepState.Failed,
                            stepRecord.SourceSize,
                            stepRecord.SourceLastWriteTicks,
                            stepRecord.Sha256,
                            false,
                            false,
                            cancellationToken).ConfigureAwait(false);
                        reconciledSteps++;
                    }
                    else if (!sourceExists && destinationMatches)
                    {
                        await _journal.UpdateStepAsync(
                            operationId,
                            stepRecord.Sequence,
                            OperationStepState.Done,
                            stepRecord.SourceSize,
                            stepRecord.SourceLastWriteTicks,
                            stepRecord.Sha256,
                            false,
                            false,
                            cancellationToken).ConfigureAwait(false);
                        reconciledSteps++;
                    }
                    else if (sourceMatches && destinationMatches)
                    {
                        await _journal.UpdateStepAsync(
                            operationId,
                            stepRecord.Sequence,
                            OperationStepState.Done,
                            stepRecord.SourceSize,
                            stepRecord.SourceLastWriteTicks,
                            stepRecord.Sha256,
                            true,
                            false,
                            cancellationToken).ConfigureAwait(false);
                        reconciledSteps++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or ArgumentException or NotSupportedException or SecurityException)
                {
                    // Keep ambiguous steps Started. The operation is marked NeedsAttention below.
                }
            }

            var stagingNote = removedStagingFiles == 0
                ? string.Empty
                : $" {removedStagingFiles} unpublished staging copy(ies) of Jump Start's own were removed because the source was verified intact.";
            var message = reconciledSteps == 0
                ? "Jump Start restarted while this operation was in progress. No filesystem entries were changed; inspect its journal and files manually."
                : $"Jump Start restarted while this operation was in progress. {reconciledSteps} step(s) were reconciled from the journal and the files on disk; no media file was moved or changed.{stagingNote} Inspect the operation before proceeding.";
            await _journal.UpdateOperationAsync(operationId, OperationState.NeedsAttention, message, cancellationToken).ConfigureAwait(false);

            // When the primary video is proven at its destination, Jellyfin will index it as a new item; the watch data
            // journaled before the move is restored to it in the background, after Jellyfin has found it.
            await OweUserDataRestoreAsync(operationId, primary => primary.State == OperationStepState.Done ? primary.DestinationPath : null, cancellationToken).ConfigureAwait(false);
            try
            {
                _ = await _librarySynchronizer.ReportChangeCompleteAsync(operation.Steps.Select(ToPlanStep).ToArray(), null, [], CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
            {
                // Recovery already left the operation in NeedsAttention; Jellyfin's regular scan remains available.
            }
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    /// <summary>
    /// Restores journaled watch data that crash recovery or an unfinished rollback still owes to the Jellyfin item at
    /// the recorded path. Only Jellyfin's user data changes; no file is touched. The merge only adds history.
    /// </summary>
    /// <returns>True when nothing is owed any more.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The path comes from the internal journal and must lie inside one of the operation's configured roots before it is probed.")]
    internal async Task<bool> RetryOwedUserDataRestoreAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var operation = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false);
            if (operation?.UserDataRestorePath is not string path)
            {
                return true;
            }

            if (operation.UserData.Count == 0)
            {
                await _journal.SetUserDataRestorePathAsync(operationId, null, cancellationToken).ConfigureAwait(false);
                return true;
            }

            // Wait for a configured root and the file itself; a missing drive or a changed root is tried again later.
            if (ConfiguredRoots(_configuration.Current, operation) is not OperationRoots roots
                || (PathValidator.CheckInside(roots.Source, path) is not null && PathValidator.CheckInside(roots.Destination, path) is not null)
                || !File.Exists(path))
            {
                return false;
            }

            var restored = await _librarySynchronizer.ReportChangeCompleteAsync(operation.Steps.Select(ToPlanStep).ToArray(), path, operation.UserData, cancellationToken).ConfigureAwait(false);
            if (restored)
            {
                await _journal.SetUserDataRestorePathAsync(operationId, null, cancellationToken).ConfigureAwait(false);
            }

            return restored;
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    internal async Task<bool> RetryLibrarySynchronizationAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var operation = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false);
            if (operation is null || operation.State != OperationState.SyncPending)
            {
                return true;
            }

            var steps = operation.Steps.Select(ToPlanStep).ToArray();
            var primaryDestination = steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile)?.DestinationPath;
            var synced = await _librarySynchronizer.ReportChangeCompleteAsync(steps, primaryDestination, operation.UserData, cancellationToken).ConfigureAwait(false);
            if (synced)
            {
                await _journal.UpdateOperationAsync(operationId, OperationState.Completed, null, cancellationToken).ConfigureAwait(false);
            }

            return synced;
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    /// <summary>
    /// Finishes a rollback that a process restart interrupted, or that a failed execution started. Steps already
    /// restored (`Reverted`) and steps that never applied (`Pending`, `Failed`) are skipped; every other file step is
    /// verified and moved back, and a step whose restore is ambiguous refuses the retry without touching files.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Every path comes from the internal write-ahead journal, is confined to a configured root, and is re-validated by ValidateStep before any filesystem access.")]
    private async Task<OperationExecutionResult> ResumeInterruptedRollbackAsync(Guid operationId, JournaledOperation operation, PluginConfiguration settings, CancellationToken cancellationToken)
    {
        var roots = ConfiguredRoots(settings, operation)
            ?? throw new InvalidOperationException("The operation's root is no longer a configured root; inspect its files manually.");

        // Keep the watch data recorded since the move, so it can follow the file back to its original path.
        var primaryMove = operation.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
        var rollbackUserData = primaryMove is null ? [] : CaptureUserDataForRollback(primaryMove.DestinationPath, operation.UserData);
        await _journal.SaveUserDataSnapshotAsync(operationId, rollbackUserData, cancellationToken).ConfigureAwait(false);

        var applied = new List<AppliedStep>();
        foreach (var stepRecord in operation.Steps)
        {
            if (stepRecord.State is OperationStepState.Reverted or OperationStepState.Pending or OperationStepState.Failed)
            {
                continue;
            }

            var step = ToPlanStep(stepRecord);
            ValidateStep(roots, step);
            if (step.Kind == PlanStepKind.CreateDirectory)
            {
                // A folder this operation created is removed later if it is empty; a folder already removed (or
                // never created) has nothing left to restore.
                if (stepRecord.DirectoryCreated && Directory.Exists(step.DestinationPath))
                {
                    applied.Add(new AppliedStep(stepRecord.Sequence, step, false, [step.DestinationPath]));
                }
                else
                {
                    await _journal.UpdateStepAsync(operationId, stepRecord.Sequence, OperationStepState.Reverted, null, null, null, false, stepRecord.DirectoryCreated, cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            var destinationExists = File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath);
            if (destinationExists)
            {
                applied.Add(new AppliedStep(stepRecord.Sequence, step, stepRecord.SourceRetained, []));
            }
            else if (await MatchesJournalFingerprintAsync(step.SourcePath!, stepRecord, cancellationToken).ConfigureAwait(false))
            {
                // The destination is gone and the original is back with its journaled content: already restored.
                await _journal.UpdateStepAsync(
                    operationId,
                    stepRecord.Sequence,
                    OperationStepState.Reverted,
                    stepRecord.SourceSize,
                    stepRecord.SourceLastWriteTicks,
                    stepRecord.Sha256,
                    stepRecord.SourceRetained,
                    stepRecord.DirectoryCreated,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new InvalidOperationException("An interrupted rollback step has no verifiable outcome; inspect its journal and files manually.");
            }
        }

        var rolledBack = await RollBackAppliedAsync(operationId, roots, applied).ConfigureAwait(false);
        var finalState = rolledBack ? OperationState.RolledBack : OperationState.NeedsAttention;
        var message = rolledBack
            ? "The interrupted rollback was finished after explicit approval; every file passed its fingerprint verification."
            : "The rollback could not verify or revert every file. Nothing was overwritten; inspect the operation manually.";
        await _journal.UpdateOperationAsync(operationId, finalState, message, cancellationToken).ConfigureAwait(false);
        await ReportRollbackWithinGraceAsync(operationId, operation, rolledBack, rollbackUserData).ConfigureAwait(false);
        return new OperationExecutionResult { OperationId = operationId, State = finalState, ErrorMessage = rolledBack ? null : message };
    }

    /// <summary>
    /// Tells Jellyfin about a finished rollback and carries the watch data back to the original path. When Jellyfin
    /// does not find the restored file in time, the restore is journaled as owed and the background retry finishes it.
    /// </summary>
    private async Task ReportRollbackCompleteAsync(Guid operationId, JournaledOperation operation, bool rolledBack, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
    {
        var primaryMove = operation.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
        var restored = false;
        try
        {
            restored = await _librarySynchronizer.ReportChangeCompleteAsync(
                operation.Steps.Select(ToPlanStep).ToArray(),
                rolledBack ? primaryMove?.SourcePath : null,
                rolledBack ? userData : [],
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            // The rollback is already durable; the watch data is restored by the background retry below.
        }

        if (!rolledBack)
        {
            return;
        }

        if (restored)
        {
            if (operation.UserDataRestorePath is not null)
            {
                await _journal.SetUserDataRestorePathAsync(operationId, null, CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        await OweUserDataRestoreAsync(operationId, primary => primary.SourcePath, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Records that the journaled watch data still has to reach the primary video at the path <paramref name="target"/>
    /// picks, when the operation has watch data to restore. Nothing is recorded when the target is unknown.
    /// </summary>
    private async Task OweUserDataRestoreAsync(Guid operationId, Func<JournaledOperationStep, string?> target, CancellationToken cancellationToken)
    {
        var current = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false);
        var primary = current?.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
        if (current is null || primary is null || current.UserData.Count == 0 || target(primary) is not string path)
        {
            return;
        }

        await _journal.SetUserDataRestorePathAsync(operationId, path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reconciles a rollback that a process restart interrupted (a manual rollback, or the automatic rollback after a
    /// failed execution). Only outcomes proven by the journaled fingerprints are recorded and no media file is moved.
    /// When every file step is proven restored, the empty folders the operation created are removed and the
    /// operation becomes `RolledBack`; otherwise it stays `RollingBack` until an approved retry finishes it.
    /// </summary>
    private async Task ReconcileInterruptedRollbackAsync(Guid operationId, JournaledOperation operation, CancellationToken cancellationToken)
    {
        if (ConfiguredRoots(_configuration.Current, operation) is not OperationRoots roots)
        {
            await _journal.UpdateOperationAsync(
                operationId,
                OperationState.NeedsAttention,
                "The configured root changed while this rollback was interrupted. Inspect its journal and files manually.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var stepRecord in operation.Steps)
        {
            if (stepRecord.State is not (OperationStepState.Started or OperationStepState.Done) || stepRecord.Kind != PlanStepKind.MoveFile)
            {
                continue;
            }

            if (stepRecord.SourcePath is null || stepRecord.SourceSize is null || stepRecord.Sha256 is null)
            {
                continue;
            }

            var step = new PlanStep(stepRecord.Kind, stepRecord.SourcePath, stepRecord.DestinationPath);
            try
            {
                ValidateStep(roots, step);
                var destinationMatches = File.Exists(step.DestinationPath)
                    && await MatchesJournalFingerprintAsync(step.DestinationPath, stepRecord, cancellationToken).ConfigureAwait(false);
                var sourceMatches = File.Exists(step.SourcePath)
                    && await MatchesJournalFingerprintAsync(step.SourcePath, stepRecord, cancellationToken).ConfigureAwait(false);

                if (destinationMatches && sourceMatches)
                {
                    // The verified copy was published but the source was retained: the rollback step is a delete of the destination.
                    await _journal.UpdateStepAsync(
                        operationId,
                        stepRecord.Sequence,
                        OperationStepState.Started,
                        stepRecord.SourceSize,
                        stepRecord.SourceLastWriteTicks,
                        stepRecord.Sha256,
                        true,
                        stepRecord.DirectoryCreated,
                        cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!File.Exists(step.DestinationPath) && !Directory.Exists(step.DestinationPath) && sourceMatches)
                {
                    await _journal.UpdateStepAsync(
                        operationId,
                        stepRecord.Sequence,
                        OperationStepState.Reverted,
                        stepRecord.SourceSize,
                        stepRecord.SourceLastWriteTicks,
                        stepRecord.Sha256,
                        stepRecord.SourceRetained,
                        stepRecord.DirectoryCreated,
                        cancellationToken).ConfigureAwait(false);
                }

                // Destination present and source absent with no other proof: ambiguous. Leave it for the approved retry.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or ArgumentException or NotSupportedException or SecurityException)
            {
                // Keep ambiguous steps as they are; the approved retry decides.
            }
        }

        // Decide from the journal as it is now, after the proven outcomes above were recorded.
        var current = await _journal.GetAsync(operationId, cancellationToken).ConfigureAwait(false) ?? operation;
        var unresolved = current.Steps.Count(step => step.Kind == PlanStepKind.MoveFile && step.State is OperationStepState.Started or OperationStepState.Done);
        if (unresolved > 0)
        {
            await _journal.UpdateOperationAsync(
                operationId,
                OperationState.RollingBack,
                "A rollback was interrupted by a process restart; no ambiguous file was changed. Approve the rollback again to finish it.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var directorySteps = current.Steps
            .Where(step => step.Kind == PlanStepKind.CreateDirectory && step.DirectoryCreated && step.State is OperationStepState.Started or OperationStepState.Done)
            .Select(step => new AppliedStep(step.Sequence, ToPlanStep(step), false, [step.DestinationPath]))
            .ToList();
        var foldersRemoved = RemoveCreatedDirectories(directorySteps);
        foreach (var directoryStep in directorySteps.Where(step => !Directory.Exists(step.Step.DestinationPath)))
        {
            await _journal.UpdateStepAsync(operationId, directoryStep.Sequence, OperationStepState.Reverted, null, null, null, false, true, cancellationToken).ConfigureAwait(false);
        }

        await _journal.UpdateOperationAsync(
            operationId,
            OperationState.RolledBack,
            foldersRemoved ? null : "The files were restored, but a folder Jump Start created could not be removed.",
            cancellationToken).ConfigureAwait(false);

        // Jellyfin indexes the restored file again; the watch data journaled for this operation follows it there.
        await OweUserDataRestoreAsync(operationId, primary => primary.SourcePath, cancellationToken).ConfigureAwait(false);
        try
        {
            _ = await _librarySynchronizer.ReportChangeCompleteAsync(
                operation.Steps.Select(ToPlanStep).ToArray(),
                null,
                [],
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            // The restore is already durable; Jellyfin's regular scan covers the files.
        }
    }

    /// <summary>
    /// Reads the watch data at the moved file's current path for a rollback. When Jellyfin cannot be read, the
    /// snapshot journaled before the move is used instead, so a rollback is never blocked by a user-data read.
    /// </summary>
    private IReadOnlyList<UserDataSnapshot> CaptureUserDataForRollback(string currentPath, IReadOnlyList<UserDataSnapshot> journaled)
    {
        try
        {
            var current = _librarySynchronizer.CaptureUserData(currentPath);
            return current.Count > 0 ? current : journaled;
        }
        catch (UserDataSnapshotException)
        {
            return journaled;
        }
    }

    private bool RemoveCreatedDirectories(List<AppliedStep> directorySteps)
    {
        var success = true;
        for (var index = directorySteps.Count - 1; index >= 0; index--)
        {
            var directoryStep = directorySteps[index];
            foreach (var directory in directoryStep.CreatedDirectories)
            {
                try
                {
                    _fileOperations.DeleteEmptyDirectory(directory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    success = false;
                }
            }
        }

        return success;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Every plan path is re-validated against the configured root by ValidateSteps and PathValidator before any filesystem access.")]
    private async Task<OperationExecutionResult> ExecuteCoreAsync(OrganizationPlan plan, PlanItem item, PluginConfiguration settings, CancellationToken cancellationToken)
    {
        var roots = PlanRoots(settings, plan, item);

        var videoStep = item.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
        if (videoStep is null
            || item.DestinationPath is null
            || !string.Equals(videoStep.SourcePath, item.SourcePath, PathValidator.Comparison)
            || !string.Equals(videoStep.DestinationPath, item.DestinationPath, PathValidator.Comparison))
        {
            throw new InvalidOperationException("The approved item does not match its first planned file move.");
        }

        ValidateSteps(roots, item.Steps);
        PreflightDestinationAccess(roots.Destination, item.Steps, cancellationToken);

        // Read every user's watch data before anything is journaled or moved, so it can be restored even when
        // Jellyfin has no shared provider ID to reattach it by. A failed read stops the move here.
        // Watch data still on its way to this file (a move or an undo moments ago) has to arrive before it is read.
        await AwaitBackgroundSyncsForAsync(videoStep.SourcePath!).ConfigureAwait(false);
        var userData = _librarySynchronizer.CaptureUserData(videoStep.SourcePath!);
        var operationId = Guid.NewGuid();
        await _journal.BeginAsync(operationId, roots, item.Steps, cancellationToken).ConfigureAwait(false);
        await _journal.SaveUserDataSnapshotAsync(operationId, userData, cancellationToken).ConfigureAwait(false);
        var changeBeginningReported = _librarySynchronizer.ReportChangeBeginning(item.Steps);

        var applied = new List<AppliedStep>();
        var activeSequence = -1;
        var originalsNote = string.Empty;
        OperationState finalState;
        string? finalMessage;
        try
        {
            for (var sequence = 0; sequence < item.Steps.Count; sequence++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                activeSequence = sequence;
                var step = item.Steps[sequence];
                ValidateStep(roots, step);
                if (step.Kind == PlanStepKind.CreateDirectory)
                {
                    var missingDirectories = GetMissingDirectories(roots.Destination, step.DestinationPath);
                    var created = missingDirectories.Count > 0;

                    // The Started record carries the creation intent, so recovery can tell a folder this operation
                    // created (and may later remove when empty) from one that already existed.
                    await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Started, null, null, null, false, created, cancellationToken).ConfigureAwait(false);
                    if (created)
                    {
                        _fileOperations.CreateDirectory(step.DestinationPath);
                        applied.Add(new AppliedStep(sequence, step, false, missingDirectories));
                    }

                    if (!Directory.Exists(step.DestinationPath))
                    {
                        throw new IOException("The requested destination folder was not created.");
                    }

                    await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Done, null, null, null, false, created, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var sourceInfo = new FileInfo(step.SourcePath!);
                if (!sourceInfo.Exists || sourceInfo.LinkTarget is not null)
                {
                    throw new IOException("The source file is missing or is a symbolic link.");
                }

                ValidateSourceSnapshot(step, sourceInfo);

                if (File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath))
                {
                    throw new IOException("The destination became occupied after the preview; nothing was overwritten.");
                }

                var sourceSize = sourceInfo.Length;
                var lastWriteTicks = sourceInfo.LastWriteTimeUtc.Ticks;
                var sourceHash = await HashFileAsync(step.SourcePath!, cancellationToken).ConfigureAwait(false);
                await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Started, sourceSize, lastWriteTicks, sourceHash, false, false, cancellationToken).ConfigureAwait(false);

                var sourceRetained = false;
                try
                {
                    _fileOperations.MoveFile(step.SourcePath!, step.DestinationPath);
                    applied.Add(new AppliedStep(sequence, step, false, []));
                }
                catch (CrossDeviceFileMoveException)
                {
                    // The original always stays until every step is verified; the optional removal happens afterwards.
                    await CopyAcrossVolumeAsync(
                        step.SourcePath!,
                        step.DestinationPath,
                        operationId,
                        sequence,
                        sourceSize,
                        sourceHash,
                        sourceInfo.LastWriteTimeUtc,
                        () => applied.Add(new AppliedStep(sequence, step, true, [])),
                        cancellationToken).ConfigureAwait(false);
                    sourceRetained = true;
                }

                await VerifyFileAsync(step.DestinationPath, sourceSize, sourceHash, cancellationToken).ConfigureAwait(false);
                _fileOperations.AfterFileVerified(step.DestinationPath);
                if (sourceRetained)
                {
                    await VerifyFileAsync(step.SourcePath!, sourceSize, sourceHash, cancellationToken).ConfigureAwait(false);
                    _fileOperations.AfterFileVerified(step.SourcePath!);
                }
                else if (File.Exists(step.SourcePath))
                {
                    throw new IOException("The source still exists after a same-volume move.");
                }

                await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Done, sourceSize, lastWriteTicks, sourceHash, sourceRetained, false, cancellationToken).ConfigureAwait(false);
            }

            if (settings.CrossVolumeSourcePolicy == CrossVolumeSourcePolicy.RemoveSourceAfterVerification)
            {
                var keptOriginals = 0;
                for (var index = 0; index < applied.Count; index++)
                {
                    if (applied[index].Step.Kind != PlanStepKind.MoveFile || !applied[index].SourceRetained)
                    {
                        continue;
                    }

                    if (await RemoveVerifiedSourceAsync(operationId, roots, applied[index], cancellationToken).ConfigureAwait(false))
                    {
                        applied[index] = applied[index] with { SourceRetained = false };
                    }
                    else
                    {
                        keptOriginals++;
                    }
                }

                if (keptOriginals > 0)
                {
                    originalsNote = $" {keptOriginals} original file(s) on the other drive could not be verified again or removed, so they were kept; you can delete them yourself.";
                }
            }

            await _journal.UpdateOperationAsync(
                operationId,
                OperationState.SyncPending,
                "The filesystem operation is verified and waiting for Jellyfin to refresh the destination item.",
                cancellationToken).ConfigureAwait(false);
            finalState = OperationState.Completed;
            finalMessage = originalsNote.Length == 0 ? null : originalsNote.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or CryptographicException or InvalidOperationException or ArgumentException or NotSupportedException or SecurityException or Microsoft.Data.Sqlite.SqliteException)
        {
            // A step whose file work already happened stays Started: the rollback below decides its outcome from the
            // journaled fingerprint. Only a step that provably never applied is recorded as Failed.
            if (activeSequence >= 0 && !applied.Any(step => step.Sequence == activeSequence))
            {
                try
                {
                    var journaled = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
                    var active = journaled?.Steps[activeSequence];
                    await _journal.UpdateStepAsync(
                        operationId,
                        activeSequence,
                        OperationStepState.Failed,
                        active?.SourceSize,
                        active?.SourceLastWriteTicks,
                        active?.Sha256,
                        active?.SourceRetained ?? false,
                        active?.DirectoryCreated ?? false,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception journalException) when (journalException is IOException or InvalidOperationException)
                {
                    // The journal error is reflected as NeedsAttention below; do not obscure the original failure.
                }
            }

            if (applied.Count > 0)
            {
                // Persist the rollback intent before any file moves back, so a crash during this rollback is
                // reconciled as an interrupted rollback and can be finished by an approved retry.
                await _journal.UpdateOperationAsync(
                    operationId,
                    OperationState.RollingBack,
                    "The operation failed; Jump Start is restoring the steps it had completed.",
                    CancellationToken.None).ConfigureAwait(false);
            }

            var rolledBack = await RollBackAppliedAsync(operationId, roots, applied).ConfigureAwait(false);
            finalState = rolledBack ? OperationState.RolledBack : OperationState.NeedsAttention;
            finalMessage = ex is InsufficientDestinationSpaceException
                ? ex.Message
                : "The operation failed. Completed steps were rolled back where the files still matched their journaled fingerprints.";
            await _journal.UpdateOperationAsync(operationId, finalState, finalMessage, CancellationToken.None).ConfigureAwait(false);
        }

        var moved = finalState == OperationState.Completed;
        var steps = item.Steps;
        var destination = moved ? item.DestinationPath : null;
        IReadOnlyList<UserDataSnapshot> restoreData = moved ? userData : [];
        var sync = StartBackgroundSync(
            operationId,
            destination,
            token => _librarySynchronizer.ReportChangeCompleteAsync(steps, destination, restoreData, token));
        if (await FinishesWithinGraceAsync(sync).ConfigureAwait(false))
        {
            var synchronized = await sync.Task.ConfigureAwait(false);
            ForgetBackgroundSync(operationId, sync);
            if (moved)
            {
                if (synchronized && changeBeginningReported)
                {
                    await _journal.UpdateOperationAsync(operationId, OperationState.Completed, finalMessage, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    finalState = OperationState.SyncPending;
                    finalMessage = SyncRetriedMessage + originalsNote;
                    await _journal.UpdateOperationAsync(operationId, finalState, finalMessage, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
        else if (moved)
        {
            // Jellyfin is slow to find the file (often a minute or two). The move is verified and durable, so answer
            // now; the restore finishes in the background and History shows the result.
            finalState = OperationState.SyncPending;
            var completedMessage = finalMessage;
            finalMessage = SyncInBackgroundMessage + originalsNote;
            await _journal.UpdateOperationAsync(operationId, finalState, finalMessage, CancellationToken.None).ConfigureAwait(false);
            _ = FinishBackgroundSyncAsync(operationId, sync, changeBeginningReported, completedMessage, originalsNote);
        }
        else
        {
            _ = ForgetWhenDoneAsync(operationId, sync);
        }

        return new OperationExecutionResult { OperationId = operationId, State = finalState, ErrorMessage = finalMessage };
    }

    private static async Task<bool> RunSyncAsync(Func<CancellationToken, Task<bool>> work, CancellationToken cancellationToken)
    {
        await Task.Yield();
        try
        {
            return await work(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            // The filesystem operation is already durable; a later pass retries the synchronization.
            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The token source belongs to the BackgroundSync, which is disposed when it is forgotten.")]
    private BackgroundSync StartBackgroundSync(Guid operationId, string? targetPath, Func<CancellationToken, Task<bool>> work)
    {
        var cancellation = new CancellationTokenSource();
        var sync = new BackgroundSync(cancellation, targetPath, RunSyncAsync(work, cancellation.Token));
        _backgroundSyncs[operationId] = sync;
        return sync;
    }

    private async Task<bool> FinishesWithinGraceAsync(BackgroundSync sync)
    {
        try
        {
            await sync.Task.WaitAsync(LibrarySyncGrace).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void ForgetBackgroundSync(Guid operationId, BackgroundSync sync)
    {
        _backgroundSyncs.TryRemove(new KeyValuePair<Guid, BackgroundSync>(operationId, sync));
        sync.Dispose();
    }

    private async Task ForgetWhenDoneAsync(Guid operationId, BackgroundSync sync)
    {
        await sync.Task.ConfigureAwait(false);
        ForgetBackgroundSync(operationId, sync);
    }

    /// <summary>
    /// Records the outcome of a synchronization that outlived its request. The journal changes only while the
    /// operation still waits for Jellyfin, so an undo that came first keeps its own state.
    /// </summary>
    private async Task FinishBackgroundSyncAsync(Guid operationId, BackgroundSync sync, bool changeBeginningReported, string? completedMessage, string originalsNote)
    {
        try
        {
            var synchronized = await sync.Task.ConfigureAwait(false);
            await _singleWriter.WaitAsync(sync.Token).ConfigureAwait(false);
            try
            {
                var operation = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
                if (operation?.State == OperationState.SyncPending)
                {
                    if (synchronized && changeBeginningReported)
                    {
                        await _journal.UpdateOperationAsync(operationId, OperationState.Completed, completedMessage, CancellationToken.None).ConfigureAwait(false);
                    }
                    else
                    {
                        await _journal.UpdateOperationAsync(operationId, OperationState.SyncPending, SyncRetriedMessage + originalsNote, CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                _singleWriter.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Stopped by an undo or a shutdown, or the journal could not be written: the operation stays
            // SyncPending, and the retry at the next server start finishes it.
        }
        finally
        {
            ForgetBackgroundSync(operationId, sync);
        }
    }

    /// <summary>Stops a background synchronization of the operation, if one runs, and waits until it has ended.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The task that finishes the synchronization disposes it.")]
    private async Task StopBackgroundSyncAsync(Guid operationId)
    {
        if (_backgroundSyncs.TryRemove(operationId, out var sync))
        {
            sync.Cancel();
            await sync.Task.ConfigureAwait(false);
        }
    }

    /// <summary>Waits for background synchronizations that are still bringing watch data to <paramref name="path"/>.</summary>
    private async Task AwaitBackgroundSyncsForAsync(string path)
    {
        var pending = _backgroundSyncs.Values
            .Where(sync => sync.TargetPath is not null && PathValidator.Comparer.Equals(sync.TargetPath, path))
            .Select(sync => sync.Task)
            .ToArray();
        if (pending.Length > 0)
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reports a finished undo to Jellyfin, waiting at most <see cref="LibrarySyncGrace"/>. When Jellyfin takes longer,
    /// the report goes on in the background; if Jellyfin does not find the file in time, the restore is journaled as
    /// owed and the background retry finishes it.
    /// </summary>
    private async Task ReportRollbackWithinGraceAsync(Guid operationId, JournaledOperation operation, bool rolledBack, IReadOnlyList<UserDataSnapshot> userData)
    {
        var target = rolledBack ? operation.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile)?.SourcePath : null;
        var sync = StartBackgroundSync(operationId, target, async token =>
        {
            await ReportRollbackCompleteAsync(operationId, operation, rolledBack, userData, token).ConfigureAwait(false);
            return true;
        });
        if (await FinishesWithinGraceAsync(sync).ConfigureAwait(false))
        {
            ForgetBackgroundSync(operationId, sync);
        }
        else
        {
            _ = ForgetWhenDoneAsync(operationId, sync);
        }
    }

    private async Task<bool> RollBackAppliedAsync(Guid operationId, OperationRoots roots, List<AppliedStep> applied)
    {
        var success = true;
        for (var index = applied.Count - 1; index >= 0; index--)
        {
            var appliedStep = applied[index];
            try
            {
                if (appliedStep.Step.Kind == PlanStepKind.CreateDirectory)
                {
                    foreach (var directory in appliedStep.CreatedDirectories)
                    {
                        _fileOperations.DeleteEmptyDirectory(directory);
                    }

                    await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Reverted, null, null, null, false, appliedStep.CreatedDirectories.Count > 0, CancellationToken.None).ConfigureAwait(false);
                    continue;
                }

                var entry = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
                var stepRecord = entry?.Steps[appliedStep.Sequence] ?? throw new IOException("The operation journal entry is missing.");
                ValidateStep(roots, appliedStep.Step);
                if (stepRecord.SourceSize is not long expectedSize || stepRecord.Sha256 is null)
                {
                    throw new IOException("The operation journal has no fingerprint for rollback.");
                }

                // Journal the restore intent (with the retained-source flag) before touching the files, so recovery can
                // reconcile this step from fingerprints if the process stops in the middle of the restore.
                if (stepRecord.State != OperationStepState.Started || stepRecord.SourceRetained != appliedStep.SourceRetained)
                {
                    await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Started, expectedSize, stepRecord.SourceLastWriteTicks, stepRecord.Sha256, appliedStep.SourceRetained, false, CancellationToken.None).ConfigureAwait(false);
                }

                await VerifyFileAsync(appliedStep.Step.DestinationPath, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                _fileOperations.AfterFileVerified(appliedStep.Step.DestinationPath);
                if (appliedStep.SourceRetained)
                {
                    await VerifyFileAsync(appliedStep.Step.SourcePath!, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                    _fileOperations.AfterFileVerified(appliedStep.Step.SourcePath!);
                    _fileOperations.DeleteFile(appliedStep.Step.DestinationPath);
                }
                else if (File.Exists(appliedStep.Step.SourcePath)
                    && await MatchesJournalFingerprintAsync(appliedStep.Step.SourcePath!, stepRecord, CancellationToken.None).ConfigureAwait(false))
                {
                    // An earlier copy back already put the verified original in place: only the destination is left.
                    _fileOperations.AfterFileVerified(appliedStep.Step.SourcePath!);
                    _fileOperations.DeleteFile(appliedStep.Step.DestinationPath);
                }
                else
                {
                    if (File.Exists(appliedStep.Step.SourcePath) || Directory.Exists(appliedStep.Step.SourcePath))
                    {
                        throw new IOException("The original path is occupied; rollback will not overwrite it.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(appliedStep.Step.SourcePath!)!);
                    try
                    {
                        _fileOperations.MoveFile(appliedStep.Step.DestinationPath, appliedStep.Step.SourcePath!);
                    }
                    catch (CrossDeviceFileMoveException)
                    {
                        // The original was removed from another volume after a verified copy. Copy the verified file
                        // back, verify it at the original path, and only then remove the destination.
                        await CopyBackAcrossVolumeAsync(operationId, appliedStep, stepRecord, expectedSize).ConfigureAwait(false);
                    }

                    await VerifyFileAsync(appliedStep.Step.SourcePath!, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                    _fileOperations.AfterFileVerified(appliedStep.Step.SourcePath!);
                    if (File.Exists(appliedStep.Step.DestinationPath))
                    {
                        _fileOperations.DeleteFile(appliedStep.Step.DestinationPath);
                    }
                }

                await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Reverted, expectedSize, stepRecord.SourceLastWriteTicks, stepRecord.Sha256, appliedStep.SourceRetained, false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException)
            {
                success = false;
            }
        }

        return success;
    }

    /// <summary>
    /// Removes the original of a verified cross-volume copy, when the user turned that on. The destination and the
    /// original are checked again first; a failed check or a failed delete keeps the original and is not an error.
    /// </summary>
    /// <returns><see langword="true"/> when the original is gone; <see langword="false"/> when it was kept.</returns>
    private async Task<bool> RemoveVerifiedSourceAsync(Guid operationId, OperationRoots roots, AppliedStep appliedStep, CancellationToken cancellationToken)
    {
        var entry = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
        var stepRecord = entry?.Steps[appliedStep.Sequence] ?? throw new IOException("The operation journal entry is missing.");
        if (stepRecord.SourceSize is not long expectedSize || stepRecord.Sha256 is null || stepRecord.State != OperationStepState.Done || !stepRecord.SourceRetained)
        {
            return false;
        }

        var source = appliedStep.Step.SourcePath!;
        var destination = appliedStep.Step.DestinationPath;
        try
        {
            ValidateStep(roots, appliedStep.Step);
            await VerifyFileAsync(destination, expectedSize, stepRecord.Sha256, cancellationToken).ConfigureAwait(false);
            _fileOperations.AfterFileVerified(destination);
            if (!await MatchesJournalFingerprintAsync(source, stepRecord, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            _fileOperations.AfterFileVerified(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or OperationCanceledException or ArgumentException or NotSupportedException or SecurityException)
        {
            return false;
        }

        // Journal the removal intent first. If the process stops here, recovery decides from the files: both copies
        // present means the original was kept, the original gone with a matching destination means it was removed.
        await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Started, expectedSize, stepRecord.SourceLastWriteTicks, stepRecord.Sha256, true, false, CancellationToken.None).ConfigureAwait(false);
        try
        {
            _fileOperations.DeleteVerifiedSource(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Decided from the disk below.
        }

        var removed = !File.Exists(source) && !Directory.Exists(source);
        await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Done, expectedSize, stepRecord.SourceLastWriteTicks, stepRecord.Sha256, !removed, false, CancellationToken.None).ConfigureAwait(false);
        return removed;
    }

    /// <summary>
    /// Copies a verified destination back to its original path on another volume during a rollback. A staging copy
    /// left by an interrupted earlier attempt is removed only when it is a plain file and the destination still
    /// matches its journaled fingerprint, so the destination remains the proven good copy.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Callers pass only journaled paths that ValidateStep has confined to a configured root; the staging path sits beside the confined original.")]
    private async Task CopyBackAcrossVolumeAsync(Guid operationId, AppliedStep appliedStep, JournaledOperationStep stepRecord, long expectedSize)
    {
        var source = appliedStep.Step.SourcePath!;
        var destination = appliedStep.Step.DestinationPath;
        var staging = TemporaryPath(source, operationId, appliedStep.Sequence);
        if (File.Exists(staging) || Directory.Exists(staging))
        {
            var staged = new FileInfo(staging);
            if (!staged.Exists || staged.LinkTarget is not null)
            {
                throw new IOException("An unexpected entry occupies the rollback staging path.");
            }

            await VerifyFileAsync(destination, expectedSize, stepRecord.Sha256!, CancellationToken.None).ConfigureAwait(false);
            _fileOperations.DeleteFile(staging);
        }

        var lastWrite = stepRecord.SourceLastWriteTicks is long ticks
            ? new DateTime(ticks, DateTimeKind.Utc)
            : File.GetLastWriteTimeUtc(destination);
        await CopyAcrossVolumeAsync(destination, source, operationId, appliedStep.Sequence, expectedSize, stepRecord.Sha256!, lastWrite, static () => { }, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task CopyAcrossVolumeAsync(string source, string destination, Guid operationId, int sequence, long expectedSize, string expectedHash, DateTime sourceLastWriteUtc, Action destinationPublished, CancellationToken cancellationToken)
    {
        var temporaryPath = TemporaryPath(destination, operationId, sequence);
        if (File.Exists(temporaryPath) || Directory.Exists(temporaryPath))
        {
            throw new IOException("The operation's temporary destination already exists.");
        }

        var destinationDirectory = Path.GetDirectoryName(destination) ?? throw new IOException("The destination has no parent directory.");
        var availableSpace = _fileOperations.GetAvailableFreeSpace(destinationDirectory);
        var margin = Math.Max(expectedSize / 100, MinimumCrossVolumeSpaceMargin);
        var requiredSpace = expectedSize > long.MaxValue - margin ? long.MaxValue : expectedSize + margin;
        if (availableSpace < requiredSpace)
        {
            throw new InsufficientDestinationSpaceException(requiredSpace, availableSpace);
        }

        try
        {
            var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.WriteThrough);
                await using (output.ConfigureAwait(false))
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[BufferSize];
                    while (true)
                    {
                        var count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (count == 0)
                        {
                            break;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                        hash.AppendData(buffer, 0, count);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA1849 // Flush(true) is required to request an OS-level disk flush for cross-volume staging.
                    output.Flush(flushToDisk: true);
#pragma warning restore CA1849
                    var copiedHash = Convert.ToHexString(hash.GetHashAndReset());
                    if (input.Length != expectedSize || !string.Equals(copiedHash, expectedHash, StringComparison.Ordinal))
                    {
                        throw new CryptographicException("The source changed while it was copied.");
                    }
                }
            }

            await VerifyFileAsync(temporaryPath, expectedSize, expectedHash, cancellationToken).ConfigureAwait(false);
            _fileOperations.AfterFileVerified(temporaryPath);
            File.SetLastWriteTimeUtc(temporaryPath, sourceLastWriteUtc);
            _fileOperations.MoveFile(temporaryPath, destination);
            destinationPublished();
            await VerifyFileAsync(destination, expectedSize, expectedHash, cancellationToken).ConfigureAwait(false);
            _fileOperations.AfterFileVerified(destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or OperationCanceledException or ArgumentException or NotSupportedException or SecurityException)
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    private static void ValidateSteps(OperationRoots roots, IReadOnlyList<PlanStep> steps)
    {
        if (steps.Count == 0)
        {
            throw new InvalidOperationException("The plan contains no filesystem steps.");
        }

        var destinations = new HashSet<string>(PathValidator.Comparer);
        var sources = new HashSet<string>(PathValidator.Comparer);
        var plannedDirectories = new HashSet<string>(PathValidator.Comparer);
        foreach (var step in steps)
        {
            ValidateStep(roots, step);
            if (!destinations.Add(step.DestinationPath))
            {
                throw new IOException("Two approved steps target the same filesystem path.");
            }

            if (step.Kind == PlanStepKind.CreateDirectory)
            {
                if (File.Exists(step.DestinationPath))
                {
                    throw new IOException("A file already occupies a planned destination folder.");
                }

                plannedDirectories.Add(step.DestinationPath);
                continue;
            }

            var source = step.SourcePath!;
            var sourceInfo = new FileInfo(source);
            if (!sourceInfo.Exists || sourceInfo.LinkTarget is not null)
            {
                throw new IOException("A planned source is missing or is a symbolic link.");
            }

            ValidateSourceSnapshot(step, sourceInfo);

            if (!sources.Add(source))
            {
                throw new IOException("An approved operation cannot move the same source twice.");
            }

            if (string.Equals(source, step.DestinationPath, PathValidator.Comparison))
            {
                throw new IOException("The source is already at the planned destination.");
            }

            if (File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath))
            {
                throw new IOException("A planned destination is already occupied.");
            }

            var parent = Path.GetDirectoryName(step.DestinationPath);
            if (parent is null || (!Directory.Exists(parent) && !plannedDirectories.Any(directory => PathValidator.IsBelow(directory, parent) || string.Equals(directory, parent, PathValidator.Comparison))))
            {
                throw new IOException("A destination folder has not been created or planned before its file.");
            }
        }
    }

    private static void ValidateStep(OperationRoots roots, PlanStep step)
    {
        if (PathValidator.CheckInside(roots.Destination, step.DestinationPath) is string destinationProblem)
        {
            throw new UnauthorizedAccessException("The destination is outside the configured root: " + destinationProblem);
        }

        if (step.Kind is not (PlanStepKind.CreateDirectory or PlanStepKind.MoveFile))
        {
            throw new InvalidOperationException("The plan contains an unsupported filesystem step.");
        }

        if (!string.Equals(PathValidator.Canonicalize(step.DestinationPath), step.DestinationPath, PathValidator.Comparison))
        {
            throw new UnauthorizedAccessException("The destination path is not canonical.");
        }

        if (step.Kind == PlanStepKind.MoveFile)
        {
            if (step.SourcePath is null)
            {
                throw new UnauthorizedAccessException("The plan has no source path.");
            }

            var sourceProblem = PathValidator.CheckInside(roots.Source, step.SourcePath);
            if (sourceProblem is not null)
            {
                throw new UnauthorizedAccessException("The source is outside the configured root: " + sourceProblem);
            }

            if (!string.Equals(PathValidator.Canonicalize(step.SourcePath), step.SourcePath, PathValidator.Comparison))
            {
                throw new UnauthorizedAccessException("The source path is not canonical.");
            }
        }
    }

    private static List<string> GetMissingDirectories(string root, string destination)
    {
        var missing = new List<string>();
        var current = destination;
        while (!Directory.Exists(current))
        {
            if (string.Equals(current, root, PathValidator.Comparison) || PathValidator.CheckInside(root, current) is not null)
            {
                throw new UnauthorizedAccessException("The destination directory chain leaves the configured root.");
            }

            if (File.Exists(current))
            {
                throw new IOException("A file occupies a destination directory path.");
            }

            missing.Add(current);
            current = Path.GetDirectoryName(current) ?? throw new IOException("The destination has no parent directory.");
        }

        return missing;
    }

    private void PreflightDestinationAccess(string root, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
    {
        var probedDirectories = new HashSet<string>(PathValidator.Comparer);
        foreach (var step in steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetDirectory = Path.GetDirectoryName(step.DestinationPath);
            if (targetDirectory is null)
            {
                throw new IOException("A destination path has no parent directory.");
            }

            var existingDirectory = targetDirectory;
            while (!Directory.Exists(existingDirectory))
            {
                if (string.Equals(existingDirectory, root, PathValidator.Comparison)
                    || PathValidator.CheckInside(root, existingDirectory) is not null)
                {
                    throw new UnauthorizedAccessException("The destination directory chain leaves the configured root or has no accessible parent.");
                }

                existingDirectory = Path.GetDirectoryName(existingDirectory)
                    ?? throw new IOException("The destination has no existing parent directory to probe.");
            }

            if (PathValidator.CheckInside(root, existingDirectory) is not null
                && !string.Equals(existingDirectory, root, PathValidator.Comparison))
            {
                throw new UnauthorizedAccessException("The destination probe directory is outside the configured root.");
            }

            if (probedDirectories.Add(existingDirectory))
            {
                _fileOperations.ProbeWriteAccess(existingDirectory);
            }
        }
    }

    private static void ValidateSourceSnapshot(PlanStep step, FileInfo sourceInfo)
    {
        if ((step.ExpectedSourceSize is long expectedSize && sourceInfo.Length != expectedSize)
            || (step.ExpectedSourceLastWriteTicks is long expectedTicks && sourceInfo.LastWriteTimeUtc.Ticks != expectedTicks))
        {
            throw new IOException("A source file changed after the organization preview was created.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Callers pass only journaled paths that ValidateStep has confined to a configured root.")]
    private static async Task<bool> MatchesJournalFingerprintAsync(string path, JournaledOperationStep step, CancellationToken cancellationToken)
    {
        if (step.SourceSize is not long expectedSize || step.SourceLastWriteTicks is not long expectedTicks || step.Sha256 is null)
        {
            return false;
        }

        var info = new FileInfo(path);
        if (!info.Exists || info.LinkTarget is not null || info.Length != expectedSize || info.LastWriteTimeUtc.Ticks != expectedTicks)
        {
            return false;
        }

        var actualHash = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
        return string.Equals(actualHash, step.Sha256, StringComparison.Ordinal);
    }

    private static PlanStep ToPlanStep(JournaledOperationStep step)
        => new(step.Kind, step.SourcePath, step.DestinationPath)
        {
            ExpectedSourceSize = step.SourceSize,
            ExpectedSourceLastWriteTicks = step.SourceLastWriteTicks,
        };

    /// <summary>
    /// The roots a plan item may use. Files stay inside their own root, except that an inbox item moves into the
    /// library root its plan names. Both roots must still be configured, and an inbox must not overlap that root.
    /// </summary>
    private static OperationRoots PlanRoots(PluginConfiguration settings, OrganizationPlan plan, PlanItem item)
    {
        var sourceRoot = PathValidator.Canonicalize(ConfiguredRoot(settings, plan.RootKind));
        var planRoot = PathValidator.Canonicalize(plan.RootPath);
        if (sourceRoot is null || planRoot is null || !string.Equals(sourceRoot, planRoot, PathValidator.Comparison))
        {
            throw new InvalidOperationException("The plan does not belong to the currently configured root.");
        }

        var destinationKind = item.DestinationRootKind ?? plan.RootKind;
        if (destinationKind == plan.RootKind)
        {
            if (plan.RootKind == OrganizerRootKind.Inbox)
            {
                throw new InvalidOperationException("Inbox items move into a library root; the plan names none.");
            }

            return OperationRoots.FromString(sourceRoot);
        }

        if (plan.RootKind != OrganizerRootKind.Inbox || destinationKind == OrganizerRootKind.Inbox || !Enum.IsDefined(destinationKind))
        {
            throw new InvalidOperationException("Files may only move from the inbox into a library root, or stay inside their own root.");
        }

        var destinationRoot = PathValidator.Canonicalize(ConfiguredRoot(settings, destinationKind))
            ?? throw new InvalidOperationException($"The {destinationKind} root is not configured.");
        if (string.Equals(sourceRoot, destinationRoot, PathValidator.Comparison)
            || PathValidator.IsBelow(sourceRoot, destinationRoot)
            || PathValidator.IsBelow(destinationRoot, sourceRoot))
        {
            throw new InvalidOperationException($"The inbox and the {destinationKind} root overlap; configure separate folders.");
        }

        return new OperationRoots(sourceRoot, destinationRoot);
    }

    /// <summary>The roots a journaled operation is confined to, or null if either is no longer a configured root.</summary>
    private static OperationRoots? ConfiguredRoots(PluginConfiguration settings, JournaledOperation operation)
    {
        var source = PathValidator.Canonicalize(operation.RootPath);
        var destination = PathValidator.Canonicalize(operation.DestinationRootPath ?? operation.RootPath);
        return source is null || destination is null || !IsConfiguredRoot(settings, source) || !IsConfiguredRoot(settings, destination)
            ? (OperationRoots?)null
            : new OperationRoots(source, destination);
    }

    private static bool IsConfiguredRoot(PluginConfiguration settings, string canonicalRoot)
    {
        var configuredRoots = new[] { settings.MoviesRootPath, settings.TvRootPath, settings.AnimeRootPath, settings.InboxRootPath };
        return configuredRoots
            .Select(PathValidator.Canonicalize)
            .Any(root => root is not null && string.Equals(root, canonicalRoot, PathValidator.Comparison));
    }

    private static string TemporaryPath(string destination, Guid operationId, int sequence)
        => destination + ".jumpstart-tmp-" + operationId.ToString("N") + "-" + sequence.ToString(CultureInfo.InvariantCulture);

    private static async Task VerifyFileAsync(string path, long expectedSize, string expectedHash, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != expectedSize)
        {
            throw new IOException("The destination file failed size verification.");
        }

        var actual = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actual, expectedHash, StringComparison.Ordinal))
        {
            throw new CryptographicException("The destination file failed SHA-256 verification.");
        }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var streamDisposal = stream.ConfigureAwait(false);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static string ConfiguredRoot(PluginConfiguration settings, OrganizerRootKind kind)
        => kind switch
        {
            OrganizerRootKind.Movies => settings.MoviesRootPath,
            OrganizerRootKind.Tv => settings.TvRootPath,
            OrganizerRootKind.Anime => settings.AnimeRootPath,
            OrganizerRootKind.Inbox => settings.InboxRootPath,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private sealed record AppliedStep(int Sequence, PlanStep Step, bool SourceRetained, IReadOnlyList<string> CreatedDirectories);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "This internal signal carries a user-safe preflight result from cross-volume staging.")]
    private sealed class InsufficientDestinationSpaceException : IOException
    {
        public InsufficientDestinationSpaceException(long requiredBytes, long availableBytes)
            : base(FormattableString.Invariant($"Insufficient free space for the cross-volume copy: {availableBytes} bytes available, {requiredBytes} bytes required."))
        {
        }
    }

    /// <summary>A library synchronization that may outlive the request that started it.</summary>
    private sealed class BackgroundSync(CancellationTokenSource cancellation, string? targetPath, Task<bool> task) : IDisposable
    {
        /// <summary>Gets the path whose Jellyfin item receives watch data, or null.</summary>
        public string? TargetPath { get; } = targetPath;

        /// <summary>Gets the synchronization; it never throws.</summary>
        public Task<bool> Task { get; } = task;

        /// <summary>Gets the token that stops it.</summary>
        public CancellationToken Token { get; } = cancellation.Token;

        public void Cancel()
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already finished.
            }
        }

        public void Dispose() => cancellation.Dispose();
    }
}
