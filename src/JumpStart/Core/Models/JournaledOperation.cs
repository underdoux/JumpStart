using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>A durable operation and its ordered steps.</summary>
public sealed record JournaledOperation
{
    /// <summary>Gets the operation ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the configured root the files come from.</summary>
    public required string RootPath { get; init; }

    /// <summary>Gets the configured root the files go to; null when it is <see cref="RootPath"/>.</summary>
    public string? DestinationRootPath { get; init; }

    /// <summary>Gets the roots the operation is confined to.</summary>
    public OperationRoots Roots => new(RootPath, DestinationRootPath ?? RootPath);

    /// <summary>Gets the operation state.</summary>
    public required OperationState State { get; init; }

    /// <summary>Gets the creation time.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the last update time.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Gets a safe diagnostic, if one was recorded.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Gets the ordered filesystem steps.</summary>
    public required IReadOnlyList<JournaledOperationStep> Steps { get; init; }

    /// <summary>Gets the per-user watch data captured before the operation moved its primary file.</summary>
    public IReadOnlyList<UserDataSnapshot> UserData { get; init; } = [];

    /// <summary>
    /// Gets the path whose Jellyfin item still has to receive <see cref="UserData"/>, or null when no restore is owed.
    /// </summary>
    public string? UserDataRestorePath { get; init; }
}
