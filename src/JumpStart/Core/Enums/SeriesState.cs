namespace JumpStart.Core.Enums;

/// <summary>
/// Whether a series is still airing.
/// </summary>
public enum SeriesState
{
    /// <summary>Unknown.</summary>
    Unknown = 0,

    /// <summary>New episodes are still released or planned.</summary>
    Continuing = 1,

    /// <summary>Ended or cancelled.</summary>
    Ended = 2,

    /// <summary>Not yet released.</summary>
    Unreleased = 3,
}
