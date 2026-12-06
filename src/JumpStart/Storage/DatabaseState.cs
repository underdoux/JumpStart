namespace JumpStart.Storage;

/// <summary>
/// Lifecycle state of the Jump Start database.
/// </summary>
public enum DatabaseState
{
    /// <summary>Startup has not run yet.</summary>
    NotInitialized = 0,

    /// <summary>Integrity check passed and migrations are applied.</summary>
    Ready = 1,

    /// <summary>Initialization failed; features that need storage are disabled.</summary>
    Failed = 2,
}
