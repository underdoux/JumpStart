using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using JumpStart.FileOperations;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// A bounded queue of inbox file paths waiting for a stability check (ARCHITECTURE §8). A path that is already
/// queued is dropped, so repeated watcher events cause one check. A path offered while it is being processed is
/// queued again once it is released, so a recheck that falls due during a check is not lost. When the queue is full
/// a new path is dropped; the periodic inbox scan finds it again.
/// </summary>
public sealed class InboxWorkChannel
{
    /// <summary>The default number of paths the queue holds.</summary>
    public const int DefaultCapacity = 1000;

    private readonly Channel<string> _channel;
    private readonly HashSet<string> _queued = new(PathValidator.Comparer);
    private readonly HashSet<string> _inProgress = new(PathValidator.Comparer);
    private readonly HashSet<string> _again = new(PathValidator.Comparer);
    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxWorkChannel"/> class with the default capacity.
    /// </summary>
    public InboxWorkChannel()
        : this(DefaultCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxWorkChannel"/> class.
    /// </summary>
    /// <param name="capacity">The most paths queued or in progress at once.</param>
    public InboxWorkChannel(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    }

    /// <summary>Gets the number of paths queued or being processed.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _queued.Count + _inProgress.Count;
            }
        }
    }

    /// <summary>
    /// Adds a path unless it is already queued or the queue is full. A path that is being processed is queued
    /// again when it is released. Never waits.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <returns>True when the path was added or will be queued again after its current check.</returns>
    public bool TryEnqueue(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var key = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_queued.Contains(key))
            {
                return false;
            }

            if (_inProgress.Contains(key))
            {
                return _again.Add(key);
            }

            return Write(key);
        }
    }

    /// <summary>Waits for the next path. Call <see cref="Release"/> when it has been processed.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The path.</returns>
    public async ValueTask<string> DequeueAsync(CancellationToken cancellationToken)
    {
        var key = await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _queued.Remove(key);
            _inProgress.Add(key);
        }

        return key;
    }

    /// <summary>Marks a dequeued path as processed. If it was offered while being processed, it is queued again.</summary>
    /// <param name="path">The path returned by <see cref="DequeueAsync"/>.</param>
    public void Release(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            var key = Path.GetFullPath(path);
            _inProgress.Remove(key);
            if (_again.Remove(key))
            {
                Write(key);
            }
        }
    }

    private bool Write(string key)
    {
        // Called with the gate held.
        if (!_channel.Writer.TryWrite(key))
        {
            return false;
        }

        _queued.Add(key);
        return true;
    }
}
