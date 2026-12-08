using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// Why a planned destination cannot simply be used.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every collision has a kind; zero is deliberately invalid.")]
public enum CollisionKind
{
    /// <summary>The destination holds a byte-identical copy (same size and SHA-256).</summary>
    IdenticalFile = 1,

    /// <summary>The destination holds a different file of the same title; it can become another version.</summary>
    SameMedia = 2,

    /// <summary>The destination holds a file of different or unknown media.</summary>
    DifferentMedia = 3,

    /// <summary>Another item in the same plan targets the same path.</summary>
    PlanConflict = 4,
}
