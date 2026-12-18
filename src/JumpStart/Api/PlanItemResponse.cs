using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Api;

/// <summary>One planned item as shown to the dashboard.</summary>
public sealed record PlanItemResponse
{
    /// <summary>Gets the source file of the item.</summary>
    public required string SourcePath { get; init; }

    /// <summary>Gets the planned destination, or null when the item stays for review.</summary>
    public string? DestinationPath { get; init; }

    /// <summary>Gets the configured root the destination lies in; for an inbox item, the library root it moves into.</summary>
    public OrganizerRootKind? DestinationRootKind { get; init; }

    /// <summary>Gets the media class.</summary>
    public required MediaClass Class { get; init; }

    /// <summary>Gets a value indicating whether the item was classified as anime.</summary>
    public required bool IsAnime { get; init; }

    /// <summary>Gets the identification confidence, when identified.</summary>
    public int? Confidence { get; init; }

    /// <summary>Gets the matched title, when identified.</summary>
    public string? Match { get; init; }

    /// <summary>Gets the plan status of the item.</summary>
    public required PlanItemStatus Status { get; init; }

    /// <summary>Gets human-readable reasons for the status.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];

    /// <summary>Gets the ordered filesystem steps of the item.</summary>
    public IReadOnlyList<PlanStepResponse> Steps { get; init; } = [];

    /// <summary>Gets the collisions that blocked the item.</summary>
    public IReadOnlyList<PlanCollisionResponse> Collisions { get; init; } = [];

    /// <summary>Gets other videos that look like the same movie or episode in the same version. Both are kept; a person decides.</summary>
    public IReadOnlyList<string> DuplicateCandidates { get; init; } = [];
}
