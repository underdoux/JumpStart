using System;

namespace JumpStart.Configuration;

/// <summary>
/// Reads configuration from the plugin instance Jellyfin created.
/// </summary>
internal sealed class PluginConfigurationAccessor : IPluginConfigurationAccessor
{
    /// <inheritdoc />
    public PluginConfiguration Current
    {
        get
        {
            var configuration = Plugin.Instance?.Configuration
                ?? throw new InvalidOperationException("The Jump Start plugin has not been initialized by Jellyfin.");

            // Dashboard saves are normalized in Plugin.UpdateConfiguration, but the XML file can also be
            // edited by hand. Normalizing on read guarantees no consumer ever sees an out-of-range value.
            // Normalize is idempotent and only assigns whole values.
            configuration.Normalize();
            return configuration;
        }
    }
}
