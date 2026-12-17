using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// The plan for one video and its sidecars.
/// </summary>
public sealed record PlanItem
{
    /// <summary>Gets the video's current path.</summary>
    public required string SourcePath { get; init; }

    /// <summary>Gets the video's planned path; null if no destination could be built.</summary>
    public string? DestinationPath { get; init; }

    /// <summary>Gets the configured root the destination lies in; for an inbox item, the library root it moves into.</summary>
    public OrganizerRootKind? DestinationRootKind { get; init; }

    /// <summary>Gets the content type.</summary>
    public required MediaClass Class { get; init; }

    /// <summary>Gets a value indicating whether the item is organized as anime.</summary>
    public bool IsAnime { get; init; }

    /// <summary>Gets the identification confidence (0–100); null if the item was not identified.</summary>
    public int? Confidence { get; init; }

    /// <summary>Gets the confidence band.</summary>
    public ConfidenceLevel? ConfidenceLevel => Confidence is int value ? new ConfidenceScore(value).Level : null;

    /// <summary>Gets a one-line description of the match, for example "Movie · TMDB 603 · The Matrix (1999)".</summary>
    public string? Match { get; init; }

    /// <summary>Gets the status.</summary>
    public required PlanItemStatus Status { get; init; }

    /// <summary>Gets the reasons behind the status, most important first.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];

    /// <summary>Gets the steps, in execution order.</summary>
    public IReadOnlyList<PlanStep> Steps { get; init; } = [];

    /// <summary>Gets the collisions found.</summary>
    public IReadOnlyList<PlanCollision> Collisions { get; init; } = [];
}
