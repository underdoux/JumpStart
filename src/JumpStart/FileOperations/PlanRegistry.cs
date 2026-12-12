using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>
/// Holds recently generated read-only plans so an approved execution can look its item up by plan id and
/// source path. Plans live in memory only: after a restart the caller regenerates the plan, and execution
/// revalidates every path against the current configuration and filesystem anyway.
/// </summary>
public sealed class PlanRegistry
{
    private const int MaxPlans = 16;
    private readonly ConcurrentDictionary<Guid, OrganizationPlan> _plans = new();

    /// <summary>Stores or replaces a plan, evicting the oldest entries beyond the cap.</summary>
    /// <param name="plan">The plan to remember.</param>
    public void Store(OrganizationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _plans[plan.Id] = plan;
        while (_plans.Count > MaxPlans)
        {
            var oldest = _plans.Values.OrderBy(p => p.CreatedAt).First();
            _plans.TryRemove(oldest.Id, out _);
        }
    }

    /// <summary>Gets a stored plan.</summary>
    /// <param name="planId">The plan identifier.</param>
    /// <returns>The plan, or null when unknown (evicted or after a restart).</returns>
    public OrganizationPlan? Get(Guid planId) => _plans.TryGetValue(planId, out var plan) ? plan : null;

    /// <summary>Gets the plan item with the given source path.</summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="sourcePath">The item's source path.</param>
    /// <returns>The item, or null when the plan or item is unknown.</returns>
    public PlanItem? GetItem(Guid planId, string sourcePath)
        => Get(planId) is { } plan
            ? plan.Items.FirstOrDefault(item => string.Equals(item.SourcePath, sourcePath, StringComparison.Ordinal))
            : null;
}
