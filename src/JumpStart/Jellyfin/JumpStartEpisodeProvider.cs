using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Jump Start metadata for episodes.
/// </summary>
public sealed class JumpStartEpisodeProvider : JumpStartMetadataProvider<Episode, EpisodeInfo>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartEpisodeProvider"/> class.
    /// </summary>
    /// <param name="enricher">The aggregation engine.</param>
    /// <param name="downloader">Image downloader.</param>
    /// <param name="libraryManager">Jellyfin's library.</param>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="logger">Logger.</param>
    public JumpStartEpisodeProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILibraryManager libraryManager, IPluginConfigurationAccessor configuration, ILogger<JumpStartEpisodeProvider> logger)
        : base(enricher, downloader, libraryManager, configuration, logger)
    {
    }
}
