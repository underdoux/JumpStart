using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Health;
using JumpStart.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.BackgroundJobs;

/// <summary>
/// Prepares Jump Start's storage when the server starts. A failure here disables Jump Start's
/// storage-backed features but never stops Jellyfin from starting.
/// </summary>
public sealed partial class StartupService : IHostedService
{
    private readonly IJumpStartDatabase _database;
    private readonly OperationRecoveryService _recovery;
    private readonly PluginHealth _health;
    private readonly ILogger<StartupService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="StartupService"/> class.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="recovery">The interrupted-operation recovery service.</param>
    /// <param name="health">The health tracker.</param>
    /// <param name="logger">Logger.</param>
    public StartupService(IJumpStartDatabase database, OperationRecoveryService recovery, PluginHealth health, ILogger<StartupService> logger)
    {
        _database = database;
        _recovery = recovery;
        _health = health;
        _logger = logger;
    }

    /// <inheritdoc />
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Any storage failure must be contained so it cannot prevent the Jellyfin server from starting.")]
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
            await _recovery.RecoverInterruptedAsync(cancellationToken).ConfigureAwait(false);
            _health.ReportDatabaseReady();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _health.ReportDatabaseFailed(ex.Message);
            LogStartupFailed(_logger, ex);
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Error, Message = "Jump Start could not initialize its database; organizer and history features are disabled until this is fixed")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
