using JumpStart.Storage;

namespace JumpStart.Api;

/// <summary>
/// Plugin status for the dashboard.
/// </summary>
public sealed class HealthResponse
{
    /// <summary>Gets the plugin version.</summary>
    public required string Version { get; init; }

    /// <summary>Gets the database state.</summary>
    public required DatabaseState DatabaseState { get; init; }

    /// <summary>Gets the database error, if initialization failed.</summary>
    public string? DatabaseError { get; init; }

    /// <summary>Gets the applied schema version, or -1 if not initialized.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Gets a value indicating whether dry run is on.</summary>
    public required bool DryRun { get; init; }

    /// <summary>Gets a value indicating whether automatic organization is on.</summary>
    public required bool AutomaticOrganization { get; init; }
}
