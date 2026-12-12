using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Api;

/// <summary>A complete organization plan.</summary>
public sealed record OrganizationPlanResponse
{
    /// <summary>Gets the plan identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the root kind that was scanned.</summary>
    public required OrganizerRootKind RootKind { get; init; }

    /// <summary>Gets the root path.</summary>
    public required string RootPath { get; init; }

    /// <summary>Gets when the plan was generated.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the planned items.</summary>
    public required IReadOnlyList<PlanItemResponse> Items { get; init; }

    /// <summary>Gets sidecar files that could not be associated with a video.</summary>
    public IReadOnlyList<string> OrphanSidecars { get; init; } = [];

    /// <summary>Gets scan skips with reasons.</summary>
    public IReadOnlyList<ScanSkipResponse> Skipped { get; init; } = [];

    /// <summary>Gets a value indicating whether the scan stopped at the file limit.</summary>
    public required bool Truncated { get; init; }
}
