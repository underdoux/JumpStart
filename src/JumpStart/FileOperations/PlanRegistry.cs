using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;
using JumpStart.Storage;

namespace JumpStart.FileOperations;

/// <summary>
/// Holds recently generated read-only plans so an approved execution can look its item up by plan id and
/// source path. With a plan store, the newest plans are also kept in the database and come back after a restart;
/// without one they live in memory only. Either way a plan is only a proposal: execution revalidates every path,
/// and each file's size and modification time, against the current configuration and filesystem.
/// </summary>
public sealed class PlanRegistry
{
    /// <summary>How many plans are kept, in memory and in the database.</summary>
    internal const int MaxPlans = 16;

    private readonly ConcurrentDictionary<Guid, OrganizationPlan> _plans = new();
    private readonly IPlanStore? _store;
    private readonly object _loadGate = new();
    private readonly object _persistGate = new();
    private Task _persistTail = Task.CompletedTask;
    private Task? _loading;
    private volatile bool _loaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlanRegistry"/> class that keeps plans in memory only.
    /// </summary>
    public PlanRegistry()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PlanRegistry"/> class.
    /// </summary>
    /// <param name="store">Keeps plans across a restart, or null to keep them in memory only.</param>
    public PlanRegistry(IPlanStore? store)
    {
        _store = store;
        _loaded = store is null;
    }

    /// <summary>Stores or replaces a plan, evicting the oldest entries beyond the cap.</summary>
    /// <param name="plan">The plan to remember.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the plan is kept.</returns>
    public async Task StoreAsync(OrganizationPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        _plans[plan.Id] = plan;
        EvictOldest();
        await PersistAsync(plan.Id).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes an item out of a stored plan once its files have moved, so that opening the plan again shows only what
    /// is still to do. Nothing happens when the plan or the item is unknown.
    /// </summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="sourcePath">The moved item's source path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when the item was taken out.</returns>
    public async Task<bool> RemoveItemAsync(Guid planId, string sourcePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        while (_plans.TryGetValue(planId, out var plan))
        {
            var remaining = plan.Items.Where(item => !string.Equals(item.SourcePath, sourcePath, StringComparison.Ordinal)).ToArray();
            if (remaining.Length == plan.Items.Count)
            {
                return false;
            }

            if (_plans.TryUpdate(planId, plan with { Items = remaining }, plan))
            {
                await PersistAsync(planId).WaitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets a stored plan.</summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The plan, or null when unknown (evicted, or lost because the database could not keep it).</returns>
    public async Task<OrganizationPlan?> GetAsync(Guid planId, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        return _plans.TryGetValue(planId, out var plan) ? plan : null;
    }

    /// <summary>
    /// Saves the plan as it is in memory now. Saves run one after another, so the last one written is the newest
    /// version even when two changes to the same plan overlap.
    /// </summary>
    private Task PersistAsync(Guid planId)
    {
        if (_store is not { } store)
        {
            return Task.CompletedTask;
        }

        lock (_persistGate)
        {
            _persistTail = _persistTail.ContinueWith(
                async _ =>
                {
                    if (_plans.TryGetValue(planId, out var current))
                    {
                        await store.SavePlanAsync(current, MaxPlans, CancellationToken.None).ConfigureAwait(false);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default).Unwrap();
            return _persistTail;
        }
    }

    private void EvictOldest()
    {
        while (_plans.Count > MaxPlans)
        {
            var oldest = _plans.Values.OrderBy(p => p.CreatedAt).First();
            _plans.TryRemove(oldest.Id, out _);
        }
    }

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        // Until the database is ready (it is set up when the server starts), plans live in memory and loading is
        // tried again on the next call. A plan made in the meantime wins over a stored one with the same id.
        if (_loaded || _store is not { IsAvailable: true } store)
        {
            return Task.CompletedTask;
        }

        lock (_loadGate)
        {
            _loading ??= LoadAsync(store);
            return _loading.WaitAsync(cancellationToken);
        }
    }

    private async Task LoadAsync(IPlanStore store)
    {
        try
        {
            // One shared load for every caller, so it is not cancelled with the first caller's request.
            var stored = await store.LoadPlansAsync(MaxPlans, CancellationToken.None).ConfigureAwait(false);
            foreach (var plan in stored)
            {
                _plans.TryAdd(plan.Id, plan);
            }

            EvictOldest();
            _loaded = true;
        }
        finally
        {
            if (!_loaded)
            {
                lock (_loadGate)
                {
                    _loading = null;
                }
            }
        }
    }
}
