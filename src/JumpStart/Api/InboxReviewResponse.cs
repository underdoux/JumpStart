using System;

namespace JumpStart.Api;

/// <summary>What automatic mode has prepared for the inbox. Nothing in it has been moved.</summary>
public sealed record InboxReviewResponse
{
    /// <summary>Gets how many finished downloads are not yet in a prepared plan.</summary>
    public int WaitingFiles { get; init; }

    /// <summary>Gets the newest prepared plan's identifier, or null.</summary>
    public Guid? PlanId { get; init; }

    /// <summary>Gets a value indicating whether that plan can still be opened; it is lost when the server restarts.</summary>
    public bool PlanAvailable { get; init; }

    /// <summary>Gets when the plan was prepared.</summary>
    public DateTimeOffset? PreparedAt { get; init; }

    /// <summary>Gets how many finished downloads led to the plan.</summary>
    public int NewFiles { get; init; }

    /// <summary>Gets how many items can be moved once approved.</summary>
    public int ReadyCount { get; init; }

    /// <summary>Gets how many items need a closer look.</summary>
    public int ReviewCount { get; init; }

    /// <summary>Gets how many items cannot be moved as planned.</summary>
    public int BlockedCount { get; init; }

    /// <summary>Gets why the last attempt to prepare a plan failed, or null.</summary>
    public string? LastError { get; init; }
}
