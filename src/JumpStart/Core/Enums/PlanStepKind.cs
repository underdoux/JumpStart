using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// One filesystem step of a planned operation.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every step has a kind; zero is deliberately invalid.")]
public enum PlanStepKind
{
    /// <summary>Create a folder that does not exist yet.</summary>
    CreateDirectory = 1,

    /// <summary>Move (and rename) a file.</summary>
    MoveFile = 2,
}
