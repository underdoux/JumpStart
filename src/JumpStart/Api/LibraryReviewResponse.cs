using System;
using System.Collections.Generic;

namespace JumpStart.Api;

/// <summary>Plans prepared for films and episodes Jellyfin added to a library root. Nothing in them has been moved.</summary>
public sealed record LibraryReviewResponse
{
    /// <summary>Gets a value indicating whether new library items are planned at all.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets how many added items are not yet in a prepared plan.</summary>
    public int WaitingItems { get; init; }

    /// <summary>Gets why the last attempt to prepare a plan failed, or null.</summary>
    public string? LastError { get; init; }

    /// <summary>Gets the newest prepared plan for each library root that has one.</summary>
    public IReadOnlyList<LibraryReviewPlan> Plans { get; init; } = [];
}
