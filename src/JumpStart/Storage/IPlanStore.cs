using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Storage;

/// <summary>
/// Keeps organization plans and the state of automatic mode's prepared plans across a server restart. Every
/// method is best effort: when the database is not ready or fails, plans simply live in memory only.
/// </summary>
public interface IPlanStore
{
    /// <summary>Gets a value indicating whether the database has the tables this store needs.</summary>
    bool IsAvailable { get; }

    /// <summary>Loads the newest stored plans.</summary>
    /// <param name="maxPlans">How many plans to load at most.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The plans, newest first; empty when none can be read.</returns>
    Task<IReadOnlyList<OrganizationPlan>> LoadPlansAsync(int maxPlans, CancellationToken cancellationToken);

    /// <summary>Stores or replaces a plan, then removes the oldest plans beyond <paramref name="keepNewest"/>.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="keepNewest">How many of the newest plans to keep.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the plan is stored or could not be stored.</returns>
    Task SavePlanAsync(OrganizationPlan plan, int keepNewest, CancellationToken cancellationToken);

    /// <summary>Reads the stored state of one kind of prepared plan, such as the inbox's.</summary>
    /// <param name="key">The state's name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The state as JSON, or null when none is stored or it cannot be read.</returns>
    Task<string?> GetReviewStateAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stores the state of one kind of prepared plan.</summary>
    /// <param name="key">The state's name.</param>
    /// <param name="stateJson">The state as JSON.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the state is stored or could not be stored.</returns>
    Task SaveReviewStateAsync(string key, string stateJson, CancellationToken cancellationToken);
}
