using System;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// The result of one stability check.
/// </summary>
public sealed record FileStabilityResult
{
    /// <summary>Gets the verdict.</summary>
    public required FileStabilityStatus Status { get; init; }

    /// <summary>Gets how many consecutive checks, at least the configured interval apart, saw the same size and time.</summary>
    public int UnchangedChecks { get; init; }

    /// <summary>Gets the earliest time a new check can change the verdict; null when no later check would help.</summary>
    public DateTimeOffset? NextCheckAt { get; init; }

    /// <summary>Gets a value indicating whether the file can be planned.</summary>
    public bool IsStable => Status == FileStabilityStatus.Stable;
}
