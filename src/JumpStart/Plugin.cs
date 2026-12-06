using System;
using System.Collections.Generic;
using JumpStart.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace JumpStart;

/// <summary>
/// The Jump Start plugin entry point.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>The plugin GUID. Permanent: changing it makes Jellyfin treat Jump Start as a different plugin.</summary>
    public const string PluginGuid = "869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2";

    /// <summary>The name used for the dashboard page and plugin data folder.</summary>
    public const string InternalName = "JumpStart";

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">Jellyfin XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the plugin instance created by Jellyfin.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Jump Start";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse(PluginGuid);

    /// <inheritdoc />
    public override string Description => "Metadata enricher and intelligent media organizer for Jellyfin.";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = InternalName,
                DisplayName = "Jump Start",
                EmbeddedResourcePath = $"{typeof(Plugin).Namespace}.Configuration.configPage.html",
                EnableInMainMenu = true,
                MenuIcon = "auto_fix_high",
            },
        ];
    }

    /// <summary>
    /// Validates configuration posted from the dashboard before Jellyfin saves it.
    /// Out-of-range values are clamped rather than rejected, so a save never leaves an unsafe value.
    /// </summary>
    /// <param name="configuration">The posted configuration.</param>
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration is PluginConfiguration jumpStartConfiguration)
        {
            jumpStartConfiguration.Normalize();
        }

        base.UpdateConfiguration(configuration);
    }
}
