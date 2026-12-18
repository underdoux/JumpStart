using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Jump Start metadata for movies.
/// </summary>
public sealed class JumpStartMovieProvider : JumpStartMetadataProvider<Movie, MovieInfo>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartMovieProvider"/> class.
    /// </summary>
    /// <param name="enricher">The aggregation engine.</param>
    /// <param name="downloader">Image downloader.</param>
    /// <param name="libraryManager">Jellyfin's library.</param>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="logger">Logger.</param>
    public JumpStartMovieProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILibraryManager libraryManager, IPluginConfigurationAccessor configuration, ILogger<JumpStartMovieProvider> logger)
        : base(enricher, downloader, libraryManager, configuration, logger)
    {
    }
}
