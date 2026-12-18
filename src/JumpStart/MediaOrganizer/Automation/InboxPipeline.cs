using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.FileOperations;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Checks inbox files until they are stable, then hands them on. Files that are still arriving are scheduled for
/// another check at the time the monitor names. Reads only; the handler decides what happens to a stable file.
/// </summary>
public sealed class InboxPipeline
{
    private readonly FileStabilityMonitor _monitor;
    private readonly IStableFileHandler _handler;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, DateTimeOffset> _rechecks = new(PathValidator.Comparer);
    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxPipeline"/> class.
    /// </summary>
    /// <param name="monitor">Stability monitor.</param>
    /// <param name="handler">Receives stable files.</param>
    /// <param name="timeProvider">Clock.</param>
    public InboxPipeline(FileStabilityMonitor monitor, IStableFileHandler handler, TimeProvider timeProvider)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>Gets the number of files waiting for another check.</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _rechecks.Count;
            }
        }
    }

    /// <summary>
    /// Checks one file. A stable file goes to the handler; a file still arriving is scheduled for another check;
    /// a missing or too-small file is dropped.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verdict of this check.</returns>
    public async Task<FileStabilityStatus> ProcessAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var key = Path.GetFullPath(path);
        var result = _monitor.Check(key);
        lock (_gate)
        {
            if (result.NextCheckAt is { } due && !result.IsStable)
            {
                _rechecks[key] = due;
            }
            else
            {
                _rechecks.Remove(key);
            }
        }

        if (result.NextCheckAt is null)
        {
            // Stable, missing or too small: nothing more to watch.
            _monitor.Forget(key);
        }

        if (result.IsStable)
        {
            await _handler.HandleAsync(key, cancellationToken).ConfigureAwait(false);
        }

        return result.Status;
    }

    /// <summary>Lists the files that are still arriving, with the time of their next check, soonest first.</summary>
    /// <returns>A copy of the scheduled checks.</returns>
    public IReadOnlyList<KeyValuePair<string, DateTimeOffset>> GetPending()
    {
        lock (_gate)
        {
            return [.. _rechecks.OrderBy(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal)];
        }
    }

    /// <summary>Removes and returns the files whose next check is due.</summary>
    /// <returns>The due paths.</returns>
    public IReadOnlyList<string> TakeDue()
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            var due = _rechecks.Where(r => r.Value <= now).Select(r => r.Key).ToList();
            foreach (var path in due)
            {
                _rechecks.Remove(path);
            }

            return due;
        }
    }

    /// <summary>Forgets every scheduled check, for example when automatic organization is switched off.</summary>
    public void Clear()
    {
        string[] paths;
        lock (_gate)
        {
            paths = [.. _rechecks.Keys];
            _rechecks.Clear();
        }

        foreach (var path in paths)
        {
            _monitor.Forget(path);
        }
    }
}
