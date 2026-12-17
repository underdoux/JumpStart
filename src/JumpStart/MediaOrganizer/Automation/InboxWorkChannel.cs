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
/// queued or being processed is dropped, so repeated watcher events cause one check. When the queue is full a new
/// path is dropped too; the periodic inbox scan finds it again.
/// </summary>
public sealed class InboxWorkChannel
{
    /// <summary>The default number of paths the queue holds.</summary>
    public const int DefaultCapacity = 1000;

    private readonly Channel<string> _channel;
    private readonly HashSet<string> _keys = new(PathValidator.Comparer);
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
                return _keys.Count;
            }
        }
    }

    /// <summary>Adds a path unless it is already queued or being processed, or the queue is full. Never waits.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>True when the path was added.</returns>
    public bool TryEnqueue(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var key = Path.GetFullPath(path);
        lock (_gate)
        {
            if (!_keys.Add(key))
            {
                return false;
            }

            if (_channel.Writer.TryWrite(key))
            {
                return true;
            }

            _keys.Remove(key);
            return false;
        }
    }

    /// <summary>Waits for the next path. Call <see cref="Release"/> when it has been processed.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The path.</returns>
    public ValueTask<string> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);

    /// <summary>Marks a dequeued path as processed, so it can be queued again.</summary>
    /// <param name="path">The path returned by <see cref="DequeueAsync"/>.</param>
    public void Release(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            _keys.Remove(Path.GetFullPath(path));
        }
    }
}
