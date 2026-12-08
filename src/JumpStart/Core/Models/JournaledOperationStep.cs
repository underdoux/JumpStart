using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>One write-ahead journal entry.</summary>
public sealed record JournaledOperationStep
{
    /// <summary>Gets the zero-based sequence number.</summary>
    public required int Sequence { get; init; }

    /// <summary>Gets the filesystem step kind.</summary>
    public required PlanStepKind Kind { get; init; }

    /// <summary>Gets the step state.</summary>
    public required OperationStepState State { get; init; }

    /// <summary>Gets the source path for a move.</summary>
    public string? SourcePath { get; init; }

    /// <summary>Gets the destination path.</summary>
    public required string DestinationPath { get; init; }

    /// <summary>Gets the expected size recorded before a move.</summary>
    public long? SourceSize { get; init; }

    /// <summary>Gets the source modification time ticks recorded before a move.</summary>
    public long? SourceLastWriteTicks { get; init; }

    /// <summary>Gets the SHA-256 recorded before a move.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Gets a value indicating whether a verified cross-volume copy retained its source.</summary>
    public bool SourceRetained { get; init; }

    /// <summary>Gets a value indicating whether this operation created the directory.</summary>
    public bool DirectoryCreated { get; init; }
}
