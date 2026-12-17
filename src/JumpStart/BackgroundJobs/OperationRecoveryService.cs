using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.FileOperations;
using JumpStart.Storage;
using Microsoft.Extensions.Logging;

namespace JumpStart.BackgroundJobs;

/// <summary>Marks interrupted filesystem operations for manual attention without modifying user files.</summary>
public sealed partial class OperationRecoveryService
{
    private readonly IOperationJournal _journal;
    private readonly SafeFileOperationService _operations;
    private readonly ILogger<OperationRecoveryService> _logger;

    /// <summary>Initializes a new instance of the <see cref="OperationRecoveryService"/> class.</summary>
    /// <param name="journal">The durable operation journal.</param>
    /// <param name="operations">The filesystem executor used to validate interrupted steps.</param>
    /// <param name="logger">The logger.</param>
    public OperationRecoveryService(IOperationJournal journal, SafeFileOperationService operations, ILogger<OperationRecoveryService> logger)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Finds interrupted operations and marks them for a person to inspect.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous recovery audit.</returns>
    public async Task RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        var operationIds = await _journal.GetInProgressIdsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var operationId in operationIds)
        {
            await _operations.ReconcileInterruptedOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
            LogInterrupted(_logger, operationId);
        }
    }

    /// <summary>
    /// Retries Jellyfin synchronization for operations left pending by a previous process, and restores watch data that
    /// crash recovery or an unfinished rollback still owes.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous retry pass.</returns>
    public async Task RetryPendingLibrarySynchronizationAsync(CancellationToken cancellationToken)
    {
        var syncPendingIds = await _journal.GetSyncPendingIdsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var operationId in syncPendingIds)
        {
            if (!await _operations.RetryLibrarySynchronizationAsync(operationId, cancellationToken).ConfigureAwait(false))
            {
                LogSyncPending(_logger, operationId);
            }
        }

        var restoreIds = await _journal.GetUserDataRestoreIdsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var operationId in restoreIds)
        {
            if (!await _operations.RetryOwedUserDataRestoreAsync(operationId, cancellationToken).ConfigureAwait(false))
            {
                LogUserDataRestorePending(_logger, operationId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} was interrupted by a process restart and requires manual inspection")]
    private static partial void LogInterrupted(ILogger logger, Guid operationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} is still waiting for Jellyfin to rediscover its destination")]
    private static partial void LogSyncPending(ILogger logger, Guid operationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} still has watch data to restore once Jellyfin finds its file")]
    private static partial void LogUserDataRestorePending(ILogger logger, Guid operationId);
}
