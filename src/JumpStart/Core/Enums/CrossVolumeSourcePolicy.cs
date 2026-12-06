namespace JumpStart.Core.Enums;

/// <summary>
/// What happens to the source file after a verified copy to another volume.
/// </summary>
public enum CrossVolumeSourcePolicy
{
    /// <summary>Default. The source stays in place; the user can remove retained sources later.</summary>
    KeepSource = 0,

    /// <summary>Opt-in. The source is removed only after the destination copy is verified by checksum.</summary>
    RemoveSourceAfterVerification = 1,
}
