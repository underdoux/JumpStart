using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;
using JumpStart.Storage;

namespace JumpStart.Tests.TestSupport;

/// <summary>
/// A plan store that outlives the services using it, standing in for the database across a simulated restart. Plans
/// go through the same JSON as <see cref="SqlitePlanStore"/>, so a restored plan is a copy, as it would be.
/// </summary>
internal sealed class InMemoryPlanStore : IPlanStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, (DateTimeOffset CreatedAt, string Json)> _plans = [];
    private readonly Dictionary<string, string> _states = new(StringComparer.Ordinal);

    public bool IsAvailable { get; set; } = true;

    public int PlanCount
    {
        get
        {
            lock (_gate)
            {
                return _plans.Count;
            }
        }
    }

    public Task<IReadOnlyList<OrganizationPlan>> LoadPlansAsync(int maxPlans, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<OrganizationPlan> plans = [.. _plans.Values.OrderByDescending(p => p.CreatedAt).Take(maxPlans).Select(p => SqlitePlanStore.Deserialize(p.Json))];
            return Task.FromResult(plans);
        }
    }

    public Task SavePlanAsync(OrganizationPlan plan, int keepNewest, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _plans[plan.Id] = (plan.CreatedAt, SqlitePlanStore.Serialize(plan));
            foreach (var old in _plans.OrderByDescending(p => p.Value.CreatedAt).Skip(keepNewest).Select(p => p.Key).ToList())
            {
                _plans.Remove(old);
            }
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetReviewStateAsync(string key, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_states.GetValueOrDefault(key));
        }
    }

    public Task SaveReviewStateAsync(string key, string stateJson, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _states[key] = stateJson;
        }

        return Task.CompletedTask;
    }
}
