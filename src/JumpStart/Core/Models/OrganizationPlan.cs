using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// A read-only preview of what organizing one root would do.
/// </summary>
public sealed record OrganizationPlan
{
    /// <summary>Gets the plan ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the kind of root that was scanned.</summary>
    public required OrganizerRootKind RootKind { get; init; }

    /// <summary>Gets the scanned root.</summary>
    public required string RootPath { get; init; }

    /// <summary>Gets when the plan was made.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets one item per video.</summary>
    public required IReadOnlyList<PlanItem> Items { get; init; }

    /// <summary>Gets sidecar files that match no video; they are left in place.</summary>
    public IReadOnlyList<string> OrphanSidecars { get; init; } = [];

    /// <summary>Gets entries the scanner left out.</summary>
    public IReadOnlyList<ScanSkip> Skipped { get; init; } = [];

    /// <summary>Gets a value indicating whether only part of the root was planned because of the item limit.</summary>
    public bool Truncated { get; init; }
}
