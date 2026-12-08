using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// A destination that is already taken.
/// </summary>
/// <param name="Kind">The collision kind.</param>
/// <param name="Path">The destination path that is taken.</param>
/// <param name="Message">A short explanation for the dashboard.</param>
public sealed record PlanCollision(CollisionKind Kind, string Path, string Message)
{
    /// <summary>Gets an alternative destination the user may approve, such as a version suffix.</summary>
    public string? SuggestedPath { get; init; }
}
