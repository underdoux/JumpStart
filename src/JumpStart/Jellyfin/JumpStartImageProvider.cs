using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Offers TMDB artwork for movies, series, seasons and episodes already identified by TMDB ID.
/// Jellyfin chooses and downloads the images; Jump Start only lists them.
/// </summary>
public sealed partial class JumpStartImageProvider : IRemoteImageProvider
{
    private readonly IMetadataEnricher _enricher;
    private readonly ArtworkDownloader _downloader;
    private readonly ILogger<JumpStartImageProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartImageProvider"/> class.
    /// </summary>
    /// <param name="enricher">The aggregation engine.</param>
    /// <param name="downloader">Image downloader.</param>
    /// <param name="logger">Logger.</param>
    public JumpStartImageProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILogger<JumpStartImageProvider> logger)
    {
        _enricher = enricher ?? throw new ArgumentNullException(nameof(enricher));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public string Name => ProviderNames.JumpStart;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Movie or Series or Season or Episode;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => item switch
    {
        Movie => [ImageType.Primary, ImageType.Backdrop, ImageType.Logo, ImageType.Banner, ImageType.Thumb, ImageType.Art, ImageType.Disc],
        Series => [ImageType.Primary, ImageType.Backdrop, ImageType.Logo, ImageType.Banner, ImageType.Thumb, ImageType.Art],
        _ => [ImageType.Primary],
    };

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        ItemLookupInfo? info = item switch
        {
            Movie movie => movie.GetLookupInfo(),
            Series series => series.GetLookupInfo(),
            Season season => season.GetLookupInfo(),
            Episode episode => episode.GetLookupInfo(),
            _ => null,
        };
        if (info is null)
        {
            return [];
        }

        var query = LookupQueryFactory.Create(info);
        try
        {
            var artwork = await _enricher.GetArtworkAsync(query, cancellationToken).ConfigureAwait(false);
            return artwork.Where(a => ArtworkDownloader.IsAllowed(a.Url)).Select(ToRemoteImage).ToList();
        }
        catch (ProviderUnavailableException ex)
        {
            LogImagesFailed(_logger, ex.Message);
            return [];
        }
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _downloader.GetAsync(url, cancellationToken);

    /// <summary>
    /// Maps an image kind to Jellyfin's image type.
    /// </summary>
    /// <param name="kind">The image kind.</param>
    /// <returns>Jellyfin's image type.</returns>
    internal static ImageType ToImageType(ArtworkKind kind) => kind switch
    {
        ArtworkKind.Backdrop => ImageType.Backdrop,
        ArtworkKind.Logo => ImageType.Logo,
        ArtworkKind.Banner => ImageType.Banner,
        ArtworkKind.Thumb => ImageType.Thumb,
        ArtworkKind.ClearArt => ImageType.Art,
        ArtworkKind.Disc => ImageType.Disc,
        _ => ImageType.Primary,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start could not list artwork: {Reason}")]
    private static partial void LogImagesFailed(ILogger logger, string reason);

    private RemoteImageInfo ToRemoteImage(ArtworkCandidate artwork) => new()
    {
        ProviderName = Name,
        Url = artwork.Url.AbsoluteUri,
        Width = artwork.Width,
        Height = artwork.Height,
        Language = artwork.Language,
        CommunityRating = artwork.VoteAverage,
        VoteCount = artwork.VoteCount,
        RatingType = RatingType.Score,
        Type = ToImageType(artwork.Kind),
    };
}
