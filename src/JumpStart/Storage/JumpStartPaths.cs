using System;
using System.IO;
using MediaBrowser.Common.Configuration;

namespace JumpStart.Storage;

/// <summary>
/// Locations of Jump Start's own data files. They live under Jellyfin's plugin configuration
/// folder, not the plugin install folder, which is replaced on every update.
/// </summary>
public sealed class JumpStartPaths
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartPaths"/> class.
    /// </summary>
    /// <param name="dataDirectory">The directory for Jump Start data.</param>
    public JumpStartPaths(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    /// <summary>Gets the directory that holds the database and secrets.</summary>
    public string DataDirectory { get; }

    /// <summary>Gets the SQLite database path.</summary>
    public string DatabasePath => Path.Combine(DataDirectory, "jumpstart.db");

    /// <summary>Gets the secrets file path.</summary>
    public string SecretsPath => Path.Combine(DataDirectory, "secrets.json");

    /// <summary>
    /// Creates the paths for a running Jellyfin server.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <returns>The Jump Start paths.</returns>
    public static JumpStartPaths FromApplicationPaths(IApplicationPaths applicationPaths)
    {
        ArgumentNullException.ThrowIfNull(applicationPaths);
        return new JumpStartPaths(Path.Combine(applicationPaths.PluginConfigurationsPath, Plugin.InternalName));
    }
}
