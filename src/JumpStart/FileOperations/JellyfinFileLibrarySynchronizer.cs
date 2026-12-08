using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace JumpStart.FileOperations;

/// <summary>Uses Jellyfin's supported library monitor and manager APIs after organizer file changes.</summary>
public sealed partial class JellyfinFileLibrarySynchronizer : IFileLibrarySynchronizer
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _discoveryTimeout = TimeSpan.FromSeconds(120);
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<JellyfinFileLibrarySynchronizer> _logger;

    /// <summary>Initializes a new instance of the <see cref="JellyfinFileLibrarySynchronizer"/> class.</summary>
    /// <param name="libraryMonitor">Jellyfin's filesystem change monitor.</param>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    /// <param name="logger">The logger.</param>
    public JellyfinFileLibrarySynchronizer(
        ILibraryMonitor libraryMonitor,
        ILibraryManager libraryManager,
        ILogger<JellyfinFileLibrarySynchronizer> logger)
    {
        _libraryMonitor = libraryMonitor ?? throw new ArgumentNullException(nameof(libraryMonitor));
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var succeeded = true;
        foreach (var path in AffectedPaths(steps))
        {
            try
            {
                _libraryMonitor.ReportFileSystemChangeBeginning(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                succeeded = false;
                LogMonitorBeginningFailed(_logger, ex, path);
            }
        }

        return succeeded;
    }

    /// <inheritdoc />
    public async Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var reportsSucceeded = true;
        foreach (var path in AffectedPaths(steps))
        {
            try
            {
                _libraryMonitor.ReportFileSystemChangeComplete(path, refreshPath: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                reportsSucceeded = false;
                LogMonitorCompleteFailed(_logger, ex, path);
            }
        }

        if (string.IsNullOrWhiteSpace(primaryDestination))
        {
            return reportsSucceeded;
        }

        var deadline = DateTimeOffset.UtcNow + _discoveryTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MediaBrowser.Controller.Entities.BaseItem? item = null;
            try
            {
                item = _libraryManager.FindByPath(primaryDestination, isFolder: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                reportsSucceeded = false;
                LogReattachFailed(_logger, ex, primaryDestination);
            }

            if (item is not null)
            {
                try
                {
                    await _libraryManager.ReattachUserDataAsync(item, cancellationToken).ConfigureAwait(false);
                    return reportsSucceeded;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DbException)
                {
                    LogReattachFailed(_logger, ex, primaryDestination);
                    return false;
                }
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                LogDiscoveryTimedOut(_logger, primaryDestination, _discoveryTimeout.TotalSeconds);
                return false;
            }

            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string[] AffectedPaths(IReadOnlyList<PlanStep> steps)
    {
        var seen = new HashSet<string>(PathValidator.Comparer);
        var paths = new List<string>();
        foreach (var step in steps)
        {
            if (step.Kind != PlanStepKind.MoveFile)
            {
                continue;
            }

            if (step.SourcePath is not null)
            {
                AddPath(step.SourcePath);
            }

            AddPath(step.DestinationPath);
        }

        return paths.ToArray();

        void AddPath(string path)
        {
            if (seen.Add(path))
            {
                paths.Add(path);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not suspend Jellyfin filesystem monitoring for {Path}")]
    private static partial void LogMonitorBeginningFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not request a Jellyfin refresh for {Path}")]
    private static partial void LogMonitorCompleteFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resolve or reattach Jellyfin user data for {Path}")]
    private static partial void LogReattachFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jellyfin did not rediscover the organized media at {Path} within {TimeoutSeconds} seconds")]
    private static partial void LogDiscoveryTimedOut(ILogger logger, string path, double timeoutSeconds);
}
