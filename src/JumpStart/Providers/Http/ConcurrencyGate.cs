using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JumpStart.Providers.Http;

/// <summary>
/// Lets at most a given number of callers in at once. The limit is read on every entry, so a changed setting takes
/// effect without a restart: a lower limit lets no new caller in until enough have left.
/// </summary>
internal sealed class ConcurrencyGate
{
    private readonly object _lock = new();
    private readonly LinkedList<TaskCompletionSource> _waiters = new();
    private int _active;

    /// <summary>Gets how many callers are inside.</summary>
    public int Active
    {
        get
        {
            lock (_lock)
            {
                return _active;
            }
        }
    }

    /// <summary>Waits until fewer than <paramref name="limit"/> callers are inside, then enters.</summary>
    /// <param name="limit">Reads the current limit; values below 1 count as 1.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A handle that leaves the gate when disposed.</returns>
    public async Task<IDisposable> EnterAsync(Func<int> limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limit);
        while (true)
        {
            LinkedListNode<TaskCompletionSource> node;
            lock (_lock)
            {
                if (_active < Math.Max(1, limit()))
                {
                    _active++;
                    if (_active < Math.Max(1, limit()))
                    {
                        // The limit may have been raised while others waited.
                        WakeNextLocked();
                    }

                    return new Lease(this);
                }

                node = _waiters.AddLast(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            }

            try
            {
                await node.Value.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                lock (_lock)
                {
                    if (node.List is not null)
                    {
                        _waiters.Remove(node);
                    }
                    else
                    {
                        // This waiter was woken just as it gave up; pass the turn on.
                        WakeNextLocked();
                    }
                }

                throw;
            }
        }
    }

    private void Leave()
    {
        lock (_lock)
        {
            _active--;
            WakeNextLocked();
        }
    }

    private void WakeNextLocked()
    {
        var first = _waiters.First;
        if (first is not null)
        {
            _waiters.RemoveFirst();
            first.Value.TrySetResult();
        }
    }

    private sealed class Lease(ConcurrencyGate gate) : IDisposable
    {
        private ConcurrencyGate? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Leave();
    }
}
