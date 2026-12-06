using JumpStart.Aggregation;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities.Movies;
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
    /// <param name="logger">Logger.</param>
    public JumpStartMovieProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILogger<JumpStartMovieProvider> logger)
        : base(enricher, downloader, logger)
    {
    }
}
