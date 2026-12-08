using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Storage;
using Microsoft.Extensions.Logging;

namespace JumpStart.BackgroundJobs;

/// <summary>Marks interrupted filesystem operations for manual attention without modifying user files.</summary>
public sealed partial class OperationRecoveryService
{
    private const string InterruptedMessage = "Jump Start restarted while this operation was in progress. Inspect its journal and files before taking further action.";
    private readonly IOperationJournal _journal;
    private readonly ILogger<OperationRecoveryService> _logger;

    /// <summary>Initializes a new instance of the <see cref="OperationRecoveryService"/> class.</summary>
    /// <param name="journal">The durable operation journal.</param>
    /// <param name="logger">The logger.</param>
    public OperationRecoveryService(IOperationJournal journal, ILogger<OperationRecoveryService> logger)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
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
            await _journal.UpdateOperationAsync(operationId, OperationState.NeedsAttention, InterruptedMessage, cancellationToken).ConfigureAwait(false);
            LogInterrupted(_logger, operationId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} was interrupted by a process restart and requires manual inspection")]
    private static partial void LogInterrupted(ILogger logger, Guid operationId);
}
