using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Api;

/// <summary>One planned filesystem step.</summary>
public sealed record PlanStepResponse
{
    /// <summary>Gets the step kind.</summary>
    public required PlanStepKind Kind { get; init; }

    /// <summary>Gets the file the step moves, or null for a directory step.</summary>
    public string? SourcePath { get; init; }

    /// <summary>Gets the folder to create or the file's new path.</summary>
    public required string DestinationPath { get; init; }
}
