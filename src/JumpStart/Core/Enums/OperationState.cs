using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>The durable state of one file organization operation.</summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "An operation must always be in a concrete persisted state.")]
public enum OperationState
{
    /// <summary>Filesystem work is in progress.</summary>
    Executing = 1,

    /// <summary>Filesystem steps completed and Jellyfin confirmed the destination item.</summary>
    Completed = 2,

    /// <summary>A step failed and rollback completed.</summary>
    RolledBack = 3,

    /// <summary>Rollback could not safely restore every completed step.</summary>
    NeedsAttention = 4,

    /// <summary>Filesystem work completed but Jellyfin has not confirmed the destination item yet.</summary>
    SyncPending = 5,

    /// <summary>An approved manual rollback is in progress; files are being verified and moved back.</summary>
    RollingBack = 6,
}
