using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>The durable state of one journaled filesystem step.</summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "A journal step must always be in a concrete persisted state.")]
public enum OperationStepState
{
    /// <summary>Not started.</summary>
    Pending = 1,

    /// <summary>Intent was committed before filesystem work began.</summary>
    Started = 2,

    /// <summary>The filesystem result was verified.</summary>
    Done = 3,

    /// <summary>The step failed.</summary>
    Failed = 4,

    /// <summary>The step was reversed by rollback.</summary>
    Reverted = 5,
}
