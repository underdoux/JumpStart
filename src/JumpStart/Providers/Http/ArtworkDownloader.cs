using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace JumpStart.Providers.Http;

/// <summary>
/// Downloads provider images for Jellyfin. Only HTTPS URLs on allow-listed provider hosts are fetched,
/// so a provider response cannot make the server request internal addresses (threat T6).
/// </summary>
public sealed class ArtworkDownloader
{
    /// <summary>The named HTTP client used for images.</summary>
    public const string ClientName = "JumpStart.Images";

    private static readonly HashSet<string> _allowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "image.tmdb.org",
        "assets.fanart.tv",
    };

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArtworkDownloader"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    public ArtworkDownloader(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
    }

    /// <summary>
    /// Checks whether a URL may be downloaded.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns><c>true</c> for absolute HTTPS URLs on an allowed host and the default port.</returns>
    public static bool IsAllowed(Uri? url)
        => url is { IsAbsoluteUri: true } && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && string.IsNullOrEmpty(url.UserInfo) && _allowedHosts.Contains(url.Host);

    /// <summary>
    /// Downloads an image. The caller disposes the response.
    /// </summary>
    /// <param name="url">The image URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The HTTP response.</returns>
    /// <exception cref="ArgumentException">The URL is not allowed.</exception>
    [SuppressMessage("Design", "CA1054:URI parameters should not be strings", Justification = "Jellyfin's provider interfaces pass image URLs as strings; the string is parsed and validated here.")]
    public Task<HttpResponseMessage> GetAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowed(uri))
        {
            throw new ArgumentException("Jump Start only downloads HTTPS images from known provider hosts.", nameof(url));
        }

        return _httpClientFactory.CreateClient(ClientName).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }
}
