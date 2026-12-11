using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>One journaled step as shown in the operation detail.</summary>
public sealed record OperationStepResponse
{
    /// <summary>Gets the zero-based step sequence.</summary>
    public required int Sequence { get; init; }

    /// <summary>Gets the step kind.</summary>
    public required PlanStepKind Kind { get; init; }

    /// <summary>Gets the durable step state.</summary>
    public required OperationStepState State { get; init; }

    /// <summary>Gets the file the step moves, or null for a directory step.</summary>
    public string? SourcePath { get; init; }

    /// <summary>Gets the folder the step creates or the file's new path.</summary>
    public required string DestinationPath { get; init; }

    /// <summary>Gets a value indicating whether a verified copy left the source in place.</summary>
    public required bool SourceRetained { get; init; }

    /// <summary>Gets a value indicating whether the step created its destination directory.</summary>
    public required bool DirectoryCreated { get; init; }
}
