namespace JumpStart.Core.Enums;

/// <summary>
/// The outcome of an attempt to import IMDb's ratings file.
/// </summary>
public enum ImdbImportStatus
{
    /// <summary>No attempt was made.</summary>
    None = 0,

    /// <summary>The file was downloaded and replaced the stored ratings.</summary>
    Imported = 1,

    /// <summary>The stored ratings are less than a day old, so nothing was downloaded.</summary>
    UpToDate = 2,

    /// <summary>The IMDb ratings file is turned off in the settings.</summary>
    Disabled = 3,

    /// <summary>Another import is running.</summary>
    AlreadyRunning = 4,

    /// <summary>The download or the file failed; the stored ratings were kept.</summary>
    Failed = 5,
}
