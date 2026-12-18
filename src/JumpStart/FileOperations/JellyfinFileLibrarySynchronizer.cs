using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace JumpStart.FileOperations;

/// <summary>Uses Jellyfin's supported library monitor and manager APIs after organizer file changes.</summary>
public sealed partial class JellyfinFileLibrarySynchronizer : IFileLibrarySynchronizer
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _discoveryTimeout = TimeSpan.FromSeconds(120);
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILogger<JellyfinFileLibrarySynchronizer> _logger;

    /// <summary>Initializes a new instance of the <see cref="JellyfinFileLibrarySynchronizer"/> class.</summary>
    /// <param name="libraryMonitor">Jellyfin's filesystem change monitor.</param>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    /// <param name="userManager">Jellyfin's user manager.</param>
    /// <param name="userDataManager">Jellyfin's per-user item data manager.</param>
    /// <param name="logger">The logger.</param>
    public JellyfinFileLibrarySynchronizer(
        ILibraryMonitor libraryMonitor,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        ILogger<JellyfinFileLibrarySynchronizer> logger)
    {
        _libraryMonitor = libraryMonitor ?? throw new ArgumentNullException(nameof(libraryMonitor));
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _userDataManager = userDataManager ?? throw new ArgumentNullException(nameof(userDataManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public IReadOnlyList<UserDataSnapshot> CaptureUserData(string mediaPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaPath);
        try
        {
            var item = _libraryManager.FindByPath(mediaPath, isFolder: false);
            if (item is null)
            {
                // Jellyfin has never indexed this file (for example a fresh download), so there is no watch data to keep.
                return [];
            }

            var snapshots = new List<UserDataSnapshot>();
            foreach (var user in _userManager.GetUsers())
            {
                var data = _userDataManager.GetUserData(user, item);
                if (data is null)
                {
                    continue;
                }

                var snapshot = new UserDataSnapshot
                {
                    UserId = user.Id,
                    Played = data.Played,
                    PlayCount = data.PlayCount,
                    PlaybackPositionTicks = data.PlaybackPositionTicks,
                    IsFavorite = data.IsFavorite,
                    Rating = data.Rating,
                    LastPlayedDate = data.LastPlayedDate,
                };
                if (!snapshot.IsEmpty)
                {
                    snapshots.Add(snapshot);
                }
            }

            return snapshots;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DbException)
        {
            LogCaptureFailed(_logger, ex, mediaPath);
            throw new UserDataSnapshotException(
                "Jump Start could not read the watched status of this item, so nothing was moved. Try again after Jellyfin finishes its current work.",
                ex);
        }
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
    public async Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(userData);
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

        // A file restored to a folder that is in no Jellyfin library (such as the inbox) is never indexed, so waiting
        // for it would only hold the request for the whole timeout. With watch data to carry, keep the wait.
        if (userData.Count == 0 && IsOutsideEveryLibrary(primaryDestination))
        {
            LogOutsideLibraries(_logger, primaryDestination);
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
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DbException)
                {
                    LogReattachFailed(_logger, ex, primaryDestination);
                    return false;
                }

                return RestoreUserData(item, userData, primaryDestination, cancellationToken) && reportsSucceeded;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                LogDiscoveryTimedOut(_logger, primaryDestination, _discoveryTimeout.TotalSeconds);
                return false;
            }

            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool Merge(UserItemData data, UserDataSnapshot snapshot)
    {
        var changed = false;
        if (snapshot.Played && !data.Played)
        {
            data.Played = true;
            changed = true;
        }

        if (snapshot.PlayCount > data.PlayCount)
        {
            data.PlayCount = snapshot.PlayCount;
            changed = true;
        }

        if (snapshot.PlaybackPositionTicks > 0 && data.PlaybackPositionTicks == 0 && !data.Played)
        {
            data.PlaybackPositionTicks = snapshot.PlaybackPositionTicks;
            changed = true;
        }

        if (snapshot.IsFavorite && !data.IsFavorite)
        {
            data.IsFavorite = true;
            changed = true;
        }

        if (snapshot.Rating is not null && data.Rating is null)
        {
            data.Rating = snapshot.Rating;
            changed = true;
        }

        if (snapshot.LastPlayedDate is { } lastPlayed && (data.LastPlayedDate is null || data.LastPlayedDate < lastPlayed))
        {
            data.LastPlayedDate = lastPlayed;
            changed = true;
        }

        return changed;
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read Jellyfin watch data before moving {Path}")]
    private static partial void LogCaptureFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not restore Jellyfin watch data at {Path}")]
    private static partial void LogRestoreFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Path} is in no Jellyfin library, so Jump Start does not wait for Jellyfin to find it")]
    private static partial void LogOutsideLibraries(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jellyfin did not rediscover the organized media at {Path} within {TimeoutSeconds} seconds")]
    private static partial void LogDiscoveryTimedOut(ILogger logger, string path, double timeoutSeconds);

    /// <summary>
    /// Returns true only when Jellyfin lists its library folders and none of them holds <paramref name="path"/>.
    /// When the folders cannot be read, the caller keeps waiting as before.
    /// </summary>
    private bool IsOutsideEveryLibrary(string path)
    {
        List<MediaBrowser.Model.Entities.VirtualFolderInfo>? folders;
        try
        {
            folders = _libraryManager.GetVirtualFolders();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DbException)
        {
            return false;
        }

        var canonical = PathValidator.Canonicalize(path);
        if (folders is null || folders.Count == 0 || canonical is null)
        {
            return false;
        }

        foreach (var location in folders.SelectMany(folder => folder.Locations ?? []))
        {
            var root = PathValidator.Canonicalize(location);
            if (root is null || string.Equals(root, canonical, PathValidator.Comparison) || PathValidator.IsBelow(root, canonical))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Merges captured watch data into the item's current data. A field only moves toward "more history": played
    /// stays played, the higher play count and later last-played date win, and a resume position, favorite or rating
    /// is filled in only where the item has none. Nothing a user recorded on the new item is removed, so repeating the
    /// merge on a retry is harmless.
    /// </summary>
    private bool RestoreUserData(BaseItem item, IReadOnlyList<UserDataSnapshot> userData, string path, CancellationToken cancellationToken)
    {
        var succeeded = true;
        foreach (var snapshot in userData)
        {
            try
            {
                var user = _userManager.GetUserById(snapshot.UserId);
                if (user is null)
                {
                    // The user was deleted since the move; there is nobody to restore for.
                    continue;
                }

                var data = _userDataManager.GetUserData(user, item);
                if (data is null)
                {
                    succeeded = false;
                    continue;
                }

                if (Merge(data, snapshot))
                {
                    _userDataManager.SaveUserData(user, item, data, UserDataSaveReason.Import, cancellationToken);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DbException)
            {
                succeeded = false;
                LogRestoreFailed(_logger, ex, path);
            }
        }

        return succeeded;
    }
}
