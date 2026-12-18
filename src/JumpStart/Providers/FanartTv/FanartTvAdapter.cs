using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using JumpStart.Providers.Http;

namespace JumpStart.Providers.FanartTv;

/// <summary>
/// Fanart.tv adapter: extra images (posters, backgrounds, logos, banners, thumbnails, clear art and discs) for movies
/// and series. It never searches and adds no other metadata; movies are looked up by TMDB or IMDb ID, series by
/// TheTVDB ID. It needs a Fanart.tv project API key; a personal key is optional and gives newer images sooner.
/// </summary>
internal sealed class FanartTvAdapter : IMetadataSourceAdapter, IArtworkSourceAdapter
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://webservice.fanart.tv/");

    private const string AssetHost = "assets.fanart.tv";

    private static readonly TimeSpan _cacheDuration = TimeSpan.FromDays(3);
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    // Fanart.tv's image lists and what Jellyfin calls them. Fanart.tv also has season posters and character art,
    // which Jump Start does not use.
    private static readonly (string Key, ArtworkKind Kind)[] _movieImages =
    [
        ("movieposter", ArtworkKind.Primary),
        ("moviebackground", ArtworkKind.Backdrop),
        ("hdmovielogo", ArtworkKind.Logo),
        ("movielogo", ArtworkKind.Logo),
        ("moviebanner", ArtworkKind.Banner),
        ("moviethumb", ArtworkKind.Thumb),
        ("hdmovieclearart", ArtworkKind.ClearArt),
        ("movieart", ArtworkKind.ClearArt),
        ("moviedisc", ArtworkKind.Disc),
    ];

    private static readonly (string Key, ArtworkKind Kind)[] _seriesImages =
    [
        ("tvposter", ArtworkKind.Primary),
        ("showbackground", ArtworkKind.Backdrop),
        ("hdtvlogo", ArtworkKind.Logo),
        ("clearlogo", ArtworkKind.Logo),
        ("tvbanner", ArtworkKind.Banner),
        ("tvthumb", ArtworkKind.Thumb),
        ("hdclearart", ArtworkKind.ClearArt),
        ("clearart", ArtworkKind.ClearArt),
    ];

    private readonly ProviderHttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;

    public FanartTvAdapter(ProviderHttpClient http, ISecretStore secrets, IPluginConfigurationAccessor configuration, ProviderHealthMonitor health)
    {
        _http = http;
        _secrets = secrets;
        _configuration = configuration;
        _health = health;
    }

    public MetadataSource Source => MetadataSource.FanartTv;

    public bool IsConfigured => _configuration.Current.EnableFanartTv && _secrets.GetSecret(SecretKind.FanartTvApiKey) is not null;

    public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

    public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);

    public Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<ProviderRecord?>(null);

    public async Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var (path, lists) = kind switch
        {
            MediaKind.Movie when ids.Tmdb is not null && ids.Tmdb.All(char.IsAsciiDigit) => ("v3/movies/" + ids.Tmdb, _movieImages),
            MediaKind.Movie when ids.Imdb is not null && ExternalIds.IsValidImdb(ids.Imdb) => ("v3/movies/" + ids.Imdb, _movieImages),
            MediaKind.Series when ids.Tvdb is not null && ids.Tvdb.All(char.IsAsciiDigit) => ("v3/tv/" + ids.Tvdb, _seriesImages),
            _ => (null, []),
        };

        if (path is null || path.EndsWith('/'))
        {
            return [];
        }

        var body = await GetAsync(path, _cacheDuration, cancellationToken).ConfigureAwait(false);
        return body is null ? [] : Parse(body, lists);
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_secrets.GetSecret(SecretKind.FanartTvApiKey) is null)
        {
            return new ConnectionTestResult(false, "No Fanart.tv API key is stored.");
        }

        try
        {
            // A well-known movie (The Matrix, TMDB 603), never from the cache.
            var body = await GetAsync("v3/movies/603", TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            return body is not null && Parse(body, _movieImages).Count > 0
                ? new ConnectionTestResult(true, "Fanart.tv accepted the API key.")
                : new ConnectionTestResult(false, "Fanart.tv answered, but without the expected images.");
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    internal static IReadOnlyList<ArtworkCandidate> Parse(string body, IReadOnlyList<(string Key, ArtworkKind Kind)> lists)
    {
        Dictionary<string, JsonElement>? document;
        try
        {
            document = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body, _json);
        }
        catch (JsonException)
        {
            return [];
        }

        if (document is null)
        {
            return [];
        }

        var artwork = new List<ArtworkCandidate>();
        foreach (var (key, kind) in lists)
        {
            if (!document.TryGetValue(key, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var element in list.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.Object && ToCandidate(element, kind) is ArtworkCandidate candidate)
                {
                    artwork.Add(candidate);
                }
            }
        }

        // Most-liked first within each kind, in the order of the lists above.
        return artwork
            .Select((a, index) => (a, index))
            .OrderBy(x => x.a.Kind)
            .ThenByDescending(x => x.a.VoteCount ?? 0)
            .ThenBy(x => x.index)
            .Select(x => x.a)
            .DistinctBy(a => a.Url)
            .ToList();
    }

    private static ArtworkCandidate? ToCandidate(JsonElement element, ArtworkKind kind)
    {
        FanartTvImage? image;
        try
        {
            image = element.Deserialize<FanartTvImage>(_json);
        }
        catch (JsonException)
        {
            return null;
        }

        // Fanart.tv still writes image addresses with http://; the same files are served over HTTPS.
        if (image?.Url is null || !Uri.TryCreate(image.Url, UriKind.Absolute, out var url) || !string.Equals(url.Host, AssetHost, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (url.Scheme == Uri.UriSchemeHttp)
        {
            url = new UriBuilder(url) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        }

        if (!ArtworkDownloader.IsAllowed(url))
        {
            return null;
        }

        // "00" marks an image without text.
        var language = image.Lang is { Length: 2 } lang && lang != "00" ? lang : null;
        var likes = int.TryParse(image.Likes, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : (int?)null;
        return new ArtworkCandidate(MetadataSource.FanartTv, kind, url) { Language = language, VoteCount = likes };
    }

    private async Task<string?> GetAsync(string path, TimeSpan cacheDuration, CancellationToken cancellationToken)
    {
        var request = new ProviderRequest(MetadataSource.FanartTv, path, cacheDuration) { Authorize = Authorize };
        var response = await _http.GetAsync(request, cancellationToken).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case 200:
                return response.Body;
            case 404:
                return null;
            case 401 or 403:
                _health.ReportFailure(MetadataSource.FanartTv, "API key rejected");
                throw new ProviderUnavailableException("Fanart.tv rejected the API key. Check the Fanart.tv API key in Jump Start settings.") { IsPermanent = true };
            default:
                throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"Fanart.tv answered HTTP {response.StatusCode}."));
        }
    }

    private void Authorize(HttpRequestMessage message)
    {
        // The keys go into the address only when the request is sent, so they never reach the cache key or a log.
        var key = _secrets.GetSecret(SecretKind.FanartTvApiKey)
            ?? throw new ProviderUnavailableException("No Fanart.tv API key is stored.") { IsPermanent = true };
        var address = message.RequestUri!.OriginalString + "?api_key=" + Uri.EscapeDataString(key);
        if (_secrets.GetSecret(SecretKind.FanartTvPersonalKey) is string personal)
        {
            address += "&client_key=" + Uri.EscapeDataString(personal);
        }

        message.RequestUri = new Uri(address, UriKind.Relative);
    }
}
