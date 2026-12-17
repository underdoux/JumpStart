using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>A journal operation with its ordered steps.</summary>
public sealed record OperationDetailResponse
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

    /// <summary>Gets the ordered steps.</summary>
    public required IReadOnlyList<OperationStepResponse> Steps { get; init; }
}
