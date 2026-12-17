using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Storage;

/// <summary>A durable journal entry as shown by the operation history.</summary>
public sealed record OperationHistoryEntry
{
    /// <summary>Gets the operation identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the root the operation ran in.</summary>
    public required string RootPath { get; init; }

    /// <summary>Gets the root the files went to; null when it is <see cref="RootPath"/>.</summary>
    public string? DestinationRootPath { get; init; }

    /// <summary>Gets the durable operation state.</summary>
    public required OperationState State { get; init; }

    /// <summary>Gets when the operation was journaled.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets when the operation last changed.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Gets a safe failure summary, if any.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Gets the number of steps in the operation.</summary>
    public required int StepCount { get; init; }

    /// <summary>Gets the number of finished (Done or Reverted) steps.</summary>
    public required int FinishedStepCount { get; init; }

    /// <summary>Gets the destination of the operation's first file move, which names the item; null when it moved no file.</summary>
    public string? PrimaryDestinationPath { get; init; }
}
