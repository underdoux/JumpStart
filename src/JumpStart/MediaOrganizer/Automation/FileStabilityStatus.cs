namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// The verdict of one stability check on a file in the inbox (ARCHITECTURE §7, "File stability").
/// </summary>
public enum FileStabilityStatus
{
    /// <summary>No verdict yet.</summary>
    None = 0,

    /// <summary>Every check passed: the file can be planned.</summary>
    Stable = 1,

    /// <summary>The size or modification time changed, or not enough unchanged checks have been seen yet.</summary>
    Changing = 2,

    /// <summary>The file stopped changing, but the settle delay since the last change has not passed.</summary>
    Settling = 3,

    /// <summary>The file is stable but smaller than the minimum video size, so it is not treated as a video.</summary>
    TooSmall = 4,

    /// <summary>A partial-download extension, sibling marker or unpack folder shows the download is not finished.</summary>
    IncompleteDownload = 5,

    /// <summary>The file is stable by size and time, but another program still holds it open.</summary>
    InUse = 6,

    /// <summary>The file no longer exists or cannot be read.</summary>
    Missing = 7,
}
