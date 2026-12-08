using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>The result of an approved operation.</summary>
public sealed record OperationExecutionResult
{
    /// <summary>Gets the operation ID.</summary>
    public required Guid OperationId { get; init; }

    /// <summary>Gets the final durable state.</summary>
    public required OperationState State { get; init; }

    /// <summary>Gets a safe failure summary, if any.</summary>
    public string? ErrorMessage { get; init; }
}
