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

namespace JumpStart.Providers.Omdb;

/// <summary>
/// OMDb adapter: IMDb, Rotten Tomatoes and Metacritic ratings plus basic English metadata, looked up by IMDb ID.
/// It never searches: identification is TMDB's job, and the free OMDb quota is 1,000 requests a day.
/// </summary>
internal sealed class OmdbAdapter : IMetadataSourceAdapter, IRatingSourceAdapter
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://www.omdbapi.com/");

    private static readonly TimeSpan _cacheDuration = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private readonly ProviderHttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;
    private readonly TimeProvider _timeProvider;

    public OmdbAdapter(ProviderHttpClient http, ISecretStore secrets, IPluginConfigurationAccessor configuration, ProviderHealthMonitor health, TimeProvider timeProvider)
    {
        _http = http;
        _secrets = secrets;
        _configuration = configuration;
        _health = health;
        _timeProvider = timeProvider;
    }

    public MetadataSource Source => MetadataSource.Omdb;

    public bool IsConfigured => _configuration.Current.EnableOmdb && _secrets.GetSecret(SecretKind.OmdbApiKey) is not null;

    public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

    public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        // OMDb is keyed by IMDb ID; seasons have none.
        return Task.FromResult(kind == MediaKind.Season ? null : ids.Imdb);
    }

    public async Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Kind == MediaKind.Season || !ExternalIds.IsValidImdb(providerItemId))
        {
            return null;
        }

        var title = await GetTitleAsync(providerItemId, cancellationToken, refreshCache: query.RefreshCache).ConfigureAwait(false);
        return title is null ? null : ToRecord(title, query.Kind, providerItemId);
    }

    public async Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (kind == MediaKind.Season || ids.Imdb is null)
        {
            return [];
        }

        var title = await GetTitleAsync(ids.Imdb, cancellationToken).ConfigureAwait(false);
        return title is null ? [] : Ratings(title, ids.Imdb);
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_secrets.GetSecret(SecretKind.OmdbApiKey) is null)
        {
            return new ConnectionTestResult(false, "No OMDb API key is stored.");
        }

        try
        {
            // One request against the daily quota; a well-known title.
            var title = await GetTitleAsync("tt0111161", cancellationToken, useCache: false).ConfigureAwait(false);
            return title is null
                ? new ConnectionTestResult(false, "OMDb answered, but without the expected title.")
                : new ConnectionTestResult(true, "OMDb accepted the key.");
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    internal static ProviderRecord ToRecord(OmdbTitle title, MediaKind kind, string imdbId) => new()
    {
        Source = MetadataSource.Omdb,
        Kind = kind,
        Ids = new ExternalIds { Imdb = imdbId },
        Language = "en",
        Title = Value(title.Title),
        Overview = Value(title.Plot),
        PremiereDate = DateOnly.TryParseExact(Value(title.Released), "dd MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
        RuntimeMinutes = int.TryParse(Value(title.Runtime)?.Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes > 0 ? minutes : null,
        Genres = List(title.Genre),
        ProductionLocations = List(title.Country),
        OfficialRating = Value(title.Rated) is string rated && !rated.Equals("Not Rated", StringComparison.OrdinalIgnoreCase) ? rated : null,
        Ratings = Ratings(title, imdbId),
    };

    internal static IReadOnlyList<ProviderRating> Ratings(OmdbTitle title, string imdbId)
    {
        var ratings = new List<ProviderRating>();
        var imdbUrl = new Uri("https://www.imdb.com/title/" + imdbId + "/");

        if (double.TryParse(Value(title.ImdbRating), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var imdb))
        {
            var votes = long.TryParse(Value(title.ImdbVotes)?.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : (long?)null;
            ratings.Add(new ProviderRating(RatingSource.Imdb, MetadataSource.Omdb, imdb, 10) { Votes = votes, Url = imdbUrl });
        }

        foreach (var rating in title.Ratings)
        {
            var value = Value(rating.Value);
            if (value is null)
            {
                continue;
            }

            if (string.Equals(rating.Source, "Rotten Tomatoes", StringComparison.OrdinalIgnoreCase)
                && value.EndsWith('%')
                && double.TryParse(value[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var tomatometer))
            {
                ratings.Add(new ProviderRating(RatingSource.RottenTomatoes, MetadataSource.Omdb, tomatometer, 100));
            }
            else if (string.Equals(rating.Source, "Metacritic", StringComparison.OrdinalIgnoreCase)
                && value.Split('/') is [var score, "100"]
                && double.TryParse(score, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var metascore))
            {
                ratings.Add(new ProviderRating(RatingSource.Metacritic, MetadataSource.Omdb, metascore, 100));
            }
        }

        if (ratings.All(r => r.Source != RatingSource.Metacritic)
            && double.TryParse(Value(title.Metascore), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fallback))
        {
            ratings.Add(new ProviderRating(RatingSource.Metacritic, MetadataSource.Omdb, fallback, 100));
        }

        return ratings.Where(r => r.IsValid()).ToList();
    }

    private static string? Value(string? value)
        => string.IsNullOrWhiteSpace(value) || value.Trim().Equals("N/A", StringComparison.OrdinalIgnoreCase) ? null : value.Trim();

    private static List<string> List(string? value)
        => Value(value)?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() ?? [];

    private static bool IsFound(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<OmdbTitle>(body, _json)?.Response is "True";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<OmdbTitle?> GetTitleAsync(string imdbId, CancellationToken cancellationToken, bool useCache = true, bool refreshCache = false)
    {
        var request = new ProviderRequest(MetadataSource.Omdb, "?i=" + imdbId + "&plot=full", useCache ? _cacheDuration : TimeSpan.Zero)
        {
            Authorize = Authorize,
            IsCacheable = IsFound,
            RefreshCache = refreshCache,
        };

        var response = await _http.GetAsync(request, cancellationToken).ConfigureAwait(false);
        OmdbTitle? title;
        try
        {
            title = JsonSerializer.Deserialize<OmdbTitle>(response.Body, _json);
        }
        catch (JsonException)
        {
            title = null;
        }

        if (title?.Response is "True")
        {
            return title;
        }

        // OMDb reports quota and key problems in the body, with HTTP 401 or even 200.
        var error = title?.Error ?? string.Empty;
        if (error.Contains("limit", StringComparison.OrdinalIgnoreCase))
        {
            var now = _timeProvider.GetUtcNow();
            _health.ReportQuotaExhausted(MetadataSource.Omdb, new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero));
            throw new ProviderUnavailableException("OMDb daily request limit reached; OMDb is paused until midnight UTC.") { IsPermanent = true };
        }

        if (error.Contains("key", StringComparison.OrdinalIgnoreCase) || response.StatusCode == 401)
        {
            _health.ReportFailure(MetadataSource.Omdb, "API key rejected");
            throw new ProviderUnavailableException("OMDb rejected the API key. Check the OMDb key in Jump Start settings.") { IsPermanent = true };
        }

        if (response.StatusCode is 200 or 404)
        {
            return null; // "Incorrect IMDb ID." / "Movie not found!"
        }

        throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"OMDb answered HTTP {response.StatusCode}."));
    }

    private void Authorize(HttpRequestMessage message)
    {
        var key = _secrets.GetSecret(SecretKind.OmdbApiKey)
            ?? throw new ProviderUnavailableException("No OMDb API key is stored.") { IsPermanent = true };
        message.RequestUri = new Uri(message.RequestUri!.OriginalString + "&apikey=" + Uri.EscapeDataString(key), UriKind.Relative);
    }
}
