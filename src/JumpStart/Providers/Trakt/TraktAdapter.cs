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

namespace JumpStart.Providers.Trakt;

/// <summary>
/// Trakt adapter: the Trakt community rating (0–10, with votes) for movies, series and episodes.
/// It never searches and adds no other metadata; it looks titles up by IMDb ID, or by TMDB ID when there is none.
/// It needs only a Trakt client ID: no user sign-in.
/// </summary>
internal sealed class TraktAdapter : IMetadataSourceAdapter, IRatingSourceAdapter
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://api.trakt.tv/");

    private const string TmdbPrefix = "tmdb:";

    private static readonly Uri _siteAddress = new("https://trakt.tv/");
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private readonly ProviderHttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;

    public TraktAdapter(ProviderHttpClient http, ISecretStore secrets, IPluginConfigurationAccessor configuration, ProviderHealthMonitor health)
    {
        _http = http;
        _secrets = secrets;
        _configuration = configuration;
        _health = health;
    }

    public MetadataSource Source => MetadataSource.Trakt;

    public bool IsConfigured => _configuration.Current.EnableTrakt && _secrets.GetSecret(SecretKind.TraktClientId) is not null;

    public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

    public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Task.FromResult(ItemId(kind, ids));
    }

    public async Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var ratings = await GetRatingsByItemIdAsync(query.Kind, providerItemId, query.RefreshCache, cancellationToken).ConfigureAwait(false);
        if (ratings is null)
        {
            return null;
        }

        return new ProviderRecord
        {
            Source = MetadataSource.Trakt,
            Kind = query.Kind,
            Ids = ExternalIds.IsValidImdb(providerItemId) ? new ExternalIds { Imdb = providerItemId } : new ExternalIds(),
            Ratings = ratings,
        };
    }

    public async Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var itemId = ItemId(kind, ids);
        if (itemId is null)
        {
            return [];
        }

        return await GetRatingsByItemIdAsync(kind, itemId, refreshCache: false, cancellationToken).ConfigureAwait(false) ?? [];
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_secrets.GetSecret(SecretKind.TraktClientId) is null)
        {
            return new ConnectionTestResult(false, "No Trakt client ID is stored.");
        }

        try
        {
            // A well-known title, never from the cache.
            var title = await GetTitleAsync("movies/tt0111161", TimeSpan.Zero, refreshCache: false, cancellationToken).ConfigureAwait(false);
            return title is null
                ? new ConnectionTestResult(false, "Trakt answered, but without the expected title.")
                : new ConnectionTestResult(true, "Trakt accepted the client ID.");
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    internal static IReadOnlyList<ProviderRating> Rating(double? score, long? votes, Uri? url)
    {
        // Trakt reports 0 with 0 votes for titles nobody rated; that is no rating, not a bad one.
        if (score is not double value || votes is not > 0)
        {
            return [];
        }

        var rating = new ProviderRating(RatingSource.Trakt, MetadataSource.Trakt, Math.Round(value, 2), 10) { Votes = votes, Url = url };
        return rating.IsValid() ? [rating] : [];
    }

    private static string? ItemId(MediaKind kind, ExternalIds ids)
    {
        // Trakt finds movies, series and episodes by IMDb ID. Seasons have none, and only movies and series
        // can be looked up by TMDB ID without knowing which series an episode belongs to.
        return kind switch
        {
            MediaKind.Season => null,
            _ when ids.Imdb is not null => ids.Imdb,
            MediaKind.Movie or MediaKind.Series when ids.Tmdb is not null => TmdbPrefix + ids.Tmdb,
            _ => null,
        };
    }

    private static Uri SiteUrl(string path) => new(_siteAddress, path);

    private static T? Read<T>(string body)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<ProviderRating> TitleRatings(string collection, TraktTitle title)
    {
        var slug = title.Ids?.Slug;
        return Rating(title.Rating, title.Votes, slug is null ? null : SiteUrl(collection + "/" + Uri.EscapeDataString(slug)));
    }

    private async Task<IReadOnlyList<ProviderRating>?> GetRatingsByItemIdAsync(MediaKind kind, string itemId, bool refreshCache, CancellationToken cancellationToken)
    {
        if (kind == MediaKind.Season)
        {
            return null;
        }

        var collection = kind == MediaKind.Movie ? "movies" : "shows";
        if (itemId.StartsWith(TmdbPrefix, StringComparison.Ordinal))
        {
            var tmdb = itemId[TmdbPrefix.Length..];
            if (kind is not (MediaKind.Movie or MediaKind.Series) || tmdb.Length == 0 || !tmdb.All(char.IsAsciiDigit))
            {
                return null;
            }

            var type = kind == MediaKind.Movie ? "movie" : "show";
            var results = await GetSearchAsync("search/tmdb/" + tmdb + "?type=" + type + "&extended=full", refreshCache, cancellationToken).ConfigureAwait(false);
            var found = results?.FirstOrDefault(r => string.Equals(r.Type, type, StringComparison.Ordinal));
            var title = kind == MediaKind.Movie ? found?.Movie : found?.Show;
            return title is null ? null : TitleRatings(collection, title);
        }

        if (!ExternalIds.IsValidImdb(itemId))
        {
            return null;
        }

        if (kind == MediaKind.Episode)
        {
            var results = await GetSearchAsync("search/imdb/" + itemId + "?type=episode&extended=full", refreshCache, cancellationToken).ConfigureAwait(false);
            var found = results?.FirstOrDefault(r => string.Equals(r.Type, "episode", StringComparison.Ordinal) && r.Episode is not null);
            if (found?.Episode is not TraktEpisode episode)
            {
                return null;
            }

            var slug = found.Show?.Ids?.Slug;
            var url = slug is not null && episode.Season is int season && episode.Number is int number
                ? SiteUrl(string.Create(CultureInfo.InvariantCulture, $"shows/{Uri.EscapeDataString(slug)}/seasons/{season}/episodes/{number}"))
                : null;
            return Rating(episode.Rating, episode.Votes, url);
        }

        var summary = await GetTitleAsync(collection + "/" + itemId + "?extended=full", _cacheDuration, refreshCache, cancellationToken).ConfigureAwait(false);
        return summary is null ? null : TitleRatings(collection, summary);
    }

    private async Task<TraktTitle?> GetTitleAsync(string pathAndQuery, TimeSpan cacheDuration, bool refreshCache, CancellationToken cancellationToken)
    {
        var body = await GetAsync(pathAndQuery, cacheDuration, refreshCache, cancellationToken).ConfigureAwait(false);
        return body is null ? null : Read<TraktTitle>(body);
    }

    private async Task<List<TraktSearchResult>?> GetSearchAsync(string pathAndQuery, bool refreshCache, CancellationToken cancellationToken)
    {
        var body = await GetAsync(pathAndQuery, _cacheDuration, refreshCache, cancellationToken).ConfigureAwait(false);
        return body is null ? null : Read<List<TraktSearchResult>>(body);
    }

    private async Task<string?> GetAsync(string pathAndQuery, TimeSpan cacheDuration, bool refreshCache, CancellationToken cancellationToken)
    {
        var request = new ProviderRequest(MetadataSource.Trakt, pathAndQuery, cacheDuration)
        {
            Authorize = Authorize,
            RefreshCache = refreshCache,
        };

        var response = await _http.GetAsync(request, cancellationToken).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case 200:
                return response.Body;
            case 404:
                return null;
            case 401 or 403:
                _health.ReportFailure(MetadataSource.Trakt, "client ID rejected");
                throw new ProviderUnavailableException("Trakt rejected the client ID. Check the Trakt client ID in Jump Start settings.") { IsPermanent = true };
            default:
                throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"Trakt answered HTTP {response.StatusCode}."));
        }
    }

    private void Authorize(HttpRequestMessage message)
    {
        var clientId = _secrets.GetSecret(SecretKind.TraktClientId)
            ?? throw new ProviderUnavailableException("No Trakt client ID is stored.") { IsPermanent = true };
        message.Headers.Add("trakt-api-version", "2");
        message.Headers.Add("trakt-api-key", clientId);
    }
}
