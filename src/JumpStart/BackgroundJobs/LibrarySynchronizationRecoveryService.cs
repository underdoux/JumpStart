using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.BackgroundJobs;

/// <summary>Retries pending Jellyfin library synchronization without holding up server startup.</summary>
public sealed partial class LibrarySynchronizationRecoveryService : BackgroundService
{
    private readonly OperationRecoveryService _recovery;
    private readonly ILogger<LibrarySynchronizationRecoveryService> _logger;

    /// <summary>Initializes a new instance of the <see cref="LibrarySynchronizationRecoveryService"/> class.</summary>
    /// <param name="recovery">The operation recovery service.</param>
    /// <param name="logger">The logger.</param>
    public LibrarySynchronizationRecoveryService(
        OperationRecoveryService recovery,
        ILogger<LibrarySynchronizationRecoveryService> logger)
    {
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A synchronization retry must not fault Jellyfin's hosted-service task or prevent server startup.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
            await _recovery.RetryPendingLibrarySynchronizationAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Server shutdown cancels a pending scan wait.
        }
        catch (Exception ex)
        {
            LogRetryFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Retrying pending Jellyfin library synchronization failed")]
    private static partial void LogRetryFailed(ILogger logger, Exception exception);
}
