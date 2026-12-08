using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// What will happen to one file in an organization plan.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every plan item has a status; zero is deliberately invalid.")]
public enum PlanItemStatus
{
    /// <summary>Identified with enough confidence and free of collisions; can be approved.</summary>
    Ready = 1,

    /// <summary>The file is already at the path the templates produce.</summary>
    AlreadyOrganized = 2,

    /// <summary>A person must decide: low confidence, ambiguous sidecars, an unsupported case, or a resolvable collision.</summary>
    RequiresReview = 3,

    /// <summary>Cannot be planned until something changes (missing root, collision with different media, invalid path).</summary>
    Blocked = 4,

    /// <summary>Deliberately left alone (extras, an identical copy that is already organized).</summary>
    Skipped = 5,
}
