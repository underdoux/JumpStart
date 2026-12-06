using JumpStart.Aggregation;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities.TV;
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
    /// <param name="logger">Logger.</param>
    public JumpStartEpisodeProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILogger<JumpStartEpisodeProvider> logger)
        : base(enricher, downloader, logger)
    {
    }
}
