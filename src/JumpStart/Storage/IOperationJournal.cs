using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Storage;

/// <summary>Write-ahead persistence for media filesystem operations.</summary>
public interface IOperationJournal
{
    /// <summary>Creates an operation and all pending steps atomically before filesystem mutation.</summary>
    /// <param name="operationId">The unique operation identifier.</param>
    /// <param name="roots">The configured roots: sources must lie in the source root, destinations in the destination root.</param>
    /// <param name="steps">The ordered steps to persist as pending.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task BeginAsync(Guid operationId, OperationRoots roots, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken);

    /// <summary>
    /// Persists per-user watch data for the operation. Data for a user already journaled is merged so that it only
    /// gains history: played stays played, the higher play count and later last-played date win, and the newer resume
    /// position, favorite and rating are kept when they are set.
    /// </summary>
    /// <param name="operationId">The operation ID.</param>
    /// <param name="userData">The users whose watch data was not empty.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the snapshot is durable.</returns>
    Task SaveUserDataSnapshotAsync(Guid operationId, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken);

    /// <summary>Records the path whose Jellyfin item still has to receive the journaled watch data.</summary>
    /// <param name="operationId">The operation ID.</param>
    /// <param name="path">The media path to restore to, or null when the restore is done.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the change is durable.</returns>
    Task SetUserDataRestorePathAsync(Guid operationId, string? path, CancellationToken cancellationToken);

    /// <summary>Persists a step state and its source fingerprint.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="sequence">The step's zero-based sequence.</param>
    /// <param name="state">The new durable step state.</param>
    /// <param name="size">The source size, when the step moves a file.</param>
    /// <param name="lastWriteTicks">The source modification time ticks.</param>
    /// <param name="sha256">The source file hash.</param>
    /// <param name="sourceRetained">Whether a verified copy left the source in place.</param>
    /// <param name="directoryCreated">Whether the directory step created its destination.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task UpdateStepAsync(Guid operationId, int sequence, OperationStepState state, long? size, long? lastWriteTicks, string? sha256, bool sourceRetained, bool directoryCreated, CancellationToken cancellationToken);

    /// <summary>Persists the operation state and a non-sensitive error summary.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="state">The new durable operation state.</param>
    /// <param name="errorMessage">A safe error summary, or null on success.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task UpdateOperationAsync(Guid operationId, OperationState state, string? errorMessage, CancellationToken cancellationToken);

    /// <summary>Loads a complete operation for rollback or startup recovery.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation and steps, or null if it does not exist.</returns>
    Task<JournaledOperation?> GetAsync(Guid operationId, CancellationToken cancellationToken);

    /// <summary>Gets identifiers for operations that were still executing or rolling back when the process stopped.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The in-progress operation identifiers, oldest first.</returns>
    Task<IReadOnlyList<Guid>> GetInProgressIdsAsync(CancellationToken cancellationToken);

    /// <summary>Gets identifiers for completed filesystem operations still waiting for Jellyfin synchronization.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The pending synchronization operation identifiers, oldest first.</returns>
    Task<IReadOnlyList<Guid>> GetSyncPendingIdsAsync(CancellationToken cancellationToken);

    /// <summary>Gets identifiers for operations that still owe a watch-data restore, oldest first.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation identifiers.</returns>
    Task<IReadOnlyList<Guid>> GetUserDataRestoreIdsAsync(CancellationToken cancellationToken);

    /// <summary>Gets the most recent operations for the history view, newest first.</summary>
    /// <param name="query">Paging limits.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation summaries, newest first.</returns>
    Task<IReadOnlyList<OperationHistoryEntry>> GetHistoryAsync(OperationHistoryQuery query, CancellationToken cancellationToken);
}
