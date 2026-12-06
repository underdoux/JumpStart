namespace JumpStart.Configuration;

/// <summary>
/// Gives services the current plugin configuration without depending on the static plugin instance.
/// </summary>
public interface IPluginConfigurationAccessor
{
    /// <summary>Gets the current configuration.</summary>
    PluginConfiguration Current { get; }
}
