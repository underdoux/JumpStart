using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Api;

/// <summary>One collision reported by the planner.</summary>
public sealed record PlanCollisionResponse
{
    /// <summary>Gets the collision kind.</summary>
    public required CollisionKind Kind { get; init; }

    /// <summary>Gets the affected path.</summary>
    public required string Path { get; init; }

    /// <summary>Gets a safe explanation.</summary>
    public required string Message { get; init; }

    /// <summary>Gets an alternative destination, when the planner proposed one.</summary>
    public string? SuggestedPath { get; init; }
}
