using System;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>One prepared plan for items Jellyfin added to a library root.</summary>
public sealed record LibraryReviewPlan
{
    /// <summary>Gets the library root the items are in.</summary>
    public OrganizerRootKind RootKind { get; init; }

    /// <summary>Gets the plan's identifier.</summary>
    public Guid PlanId { get; init; }

    /// <summary>Gets a value indicating whether the plan can still be opened; it is lost when the server restarts.</summary>
    public bool PlanAvailable { get; init; }

    /// <summary>Gets when the plan was prepared.</summary>
    public DateTimeOffset PreparedAt { get; init; }

    /// <summary>Gets how many added items the plan covers.</summary>
    public int NewItems { get; init; }

    /// <summary>Gets how many items can be moved once approved.</summary>
    public int ReadyCount { get; init; }

    /// <summary>Gets how many items need a closer look.</summary>
    public int ReviewCount { get; init; }

    /// <summary>Gets how many items cannot be moved as planned.</summary>
    public int BlockedCount { get; init; }
}
