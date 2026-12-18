using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Providers.Http;

namespace JumpStart.Providers.Tmdb;

/// <summary>
/// TMDB v3 adapter: search, external-ID lookup and details for movies, series, seasons and episodes,
/// and lookup of an episode by its air date.
/// </summary>
internal sealed class TmdbAdapter : IMetadataSourceAdapter, IEpisodeDateLookup
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://api.themoviedb.org/3/");

    private static readonly TimeSpan _searchCache = TimeSpan.FromHours(24);
    private static readonly TimeSpan _detailsCache = TimeSpan.FromDays(7);
    private static readonly TimeSpan _episodeCache = TimeSpan.FromDays(3);
    private static readonly TimeSpan _endedEpisodeCache = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly ProviderHttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;

    public TmdbAdapter(ProviderHttpClient http, ISecretStore secrets, IPluginConfigurationAccessor configuration)
    {
        _http = http;
        _secrets = secrets;
        _configuration = configuration;
    }

    public MetadataSource Source => MetadataSource.Tmdb;

    public bool IsConfigured => _configuration.Current.EnableTmdb && _secrets.GetSecret(SecretKind.TmdbApiKey) is not null;

    public async Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Kind is not (MediaKind.Movie or MediaKind.Series) || string.IsNullOrWhiteSpace(query.Title))
        {
            return [];
        }

        var type = query.Kind == MediaKind.Movie ? "movie" : "tv";
        var yearParameter = query.Kind == MediaKind.Movie ? "year" : "first_air_date_year";
        var basePath = $"search/{type}?query={Uri.EscapeDataString(query.Title.Trim())}&include_adult=false&language={Uri.EscapeDataString(query.LanguageTag)}";

        // With a year the result list is precise; if it is empty (a year off by one, say), search without it.
        TmdbPage<TmdbSearchItem>? page = null;
        if (query.Year is int year)
        {
            page = await GetAsync<TmdbPage<TmdbSearchItem>>(
                basePath + string.Create(CultureInfo.InvariantCulture, $"&{yearParameter}={year}"), _searchCache, query.RefreshCache, cancellationToken).ConfigureAwait(false);
        }

        if (page is null || page.Results.Count == 0)
        {
            page = await GetAsync<TmdbPage<TmdbSearchItem>>(basePath, _searchCache, query.RefreshCache, cancellationToken).ConfigureAwait(false);
        }

        return (page?.Results ?? []).Where(r => r.Id > 0).Take(20).Select(r => TmdbMapper.ToCandidate(r, query.Kind)).ToList();
    }

    public async Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (kind is not (MediaKind.Movie or MediaKind.Series))
        {
            return null;
        }

        if (ids.Tmdb is not null)
        {
            return ids.Tmdb;
        }

        foreach (var (value, source) in new[] { (ids.Imdb, "imdb_id"), (ids.Tvdb, "tvdb_id") })
        {
            if (value is null)
            {
                continue;
            }

            var found = await GetAsync<TmdbFindResponse>($"find/{value}?external_source={source}", _detailsCache, refreshCache: false, cancellationToken).ConfigureAwait(false);
            var match = (kind == MediaKind.Movie ? found?.MovieResults : found?.TvResults)?.FirstOrDefault(r => r.Id > 0);
            if (match is not null)
            {
                return match.Id.ToString(CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    public async Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!int.TryParse(providerItemId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return null;
        }

        var language = Uri.EscapeDataString(query.LanguageTag);
        var imageLanguages = Uri.EscapeDataString($"{query.Language},null,en");
        switch (query.Kind)
        {
            case MediaKind.Movie:
                var movie = await GetAsync<TmdbMovie>(
                    $"movie/{id}?language={language}&append_to_response=credits,release_dates,images,keywords,alternative_titles,external_ids&include_image_language={imageLanguages}",
                    _detailsCache,
                    query.RefreshCache,
                    cancellationToken).ConfigureAwait(false);
                return movie is null ? null : TmdbMapper.FromMovie(movie, query);

            case MediaKind.Series:
                var series = await GetAsync<TmdbSeries>(
                    SeriesPath(id, language, imageLanguages),
                    _detailsCache,
                    query.RefreshCache,
                    cancellationToken).ConfigureAwait(false);
                return series is null ? null : TmdbMapper.FromSeries(series, query);

            case MediaKind.Season when query.SeasonNumber is int seasonNumber and >= 0:
                var season = await GetAsync<TmdbSeason>(
                    SeasonPath(id, seasonNumber, language, imageLanguages),
                    await EpisodeCacheDurationAsync(id, language, imageLanguages, cancellationToken).ConfigureAwait(false),
                    query.RefreshCache,
                    cancellationToken).ConfigureAwait(false);
                return season is null ? null : TmdbMapper.FromSeason(season, providerItemId, query);

            case MediaKind.Episode when query.SeasonNumber is int s and >= 0 && query.EpisodeNumber is int e and >= 0:
                var episode = await GetAsync<TmdbEpisode>(
                    string.Create(CultureInfo.InvariantCulture, $"tv/{id}/season/{s}/episode/{e}?language={language}&append_to_response=credits,images,external_ids&include_image_language={imageLanguages}"),
                    await EpisodeCacheDurationAsync(id, language, imageLanguages, cancellationToken).ConfigureAwait(false),
                    query.RefreshCache,
                    cancellationToken).ConfigureAwait(false);
                return episode is null ? null : TmdbMapper.FromEpisode(episode, providerItemId, query);

            default:
                return null;
        }
    }

    public async Task<EpisodeAddress?> FindEpisodeByAirDateAsync(string seriesId, DateOnly airDate, MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!int.TryParse(seriesId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return null;
        }

        var language = Uri.EscapeDataString(query.LanguageTag);
        var imageLanguages = Uri.EscapeDataString($"{query.Language},null,en");
        var series = await GetAsync<TmdbSeries>(SeriesPath(id, language, imageLanguages), _detailsCache, refreshCache: false, cancellationToken).ConfigureAwait(false);
        if (series is null)
        {
            return null;
        }

        // A season's air date is the day its first episode aired, so the episode is in the last season that started
        // on or before that day. TMDB's season dates are sometimes a little off, so the season before is checked too.
        // Specials are left out: their dates spread over the whole run of the series.
        var seasons = series.Seasons
            .Select(s => (s.SeasonNumber, Start: TmdbMapper.ParseDate(s.AirDate)))
            .Where(s => s.SeasonNumber > 0 && s.Start is DateOnly start && start <= airDate)
            .OrderByDescending(s => s.Start)
            .ThenByDescending(s => s.SeasonNumber)
            .Take(2)
            .ToList();
        var cacheDuration = TmdbMapper.HasEnded(series) ? _endedEpisodeCache : _episodeCache;
        foreach (var (seasonNumber, _) in seasons)
        {
            var season = await GetAsync<TmdbSeason>(SeasonPath(id, seasonNumber, language, imageLanguages), cacheDuration, query.RefreshCache, cancellationToken).ConfigureAwait(false);
            var aired = season?.Episodes.Where(e => TmdbMapper.ParseDate(e.AirDate) == airDate).ToList() ?? [];
            if (aired.Count > 1)
            {
                // Two episodes on one day: the date alone does not say which one the file is.
                return null;
            }

            if (aired.Count == 1)
            {
                return new EpisodeAddress(seasonNumber, aired[0].EpisodeNumber);
            }
        }

        return null;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_secrets.GetSecret(SecretKind.TmdbApiKey) is null)
        {
            return new ConnectionTestResult(false, "No TMDB API key or read access token is stored.");
        }

        try
        {
            var response = await _http.GetAsync(Request("configuration", TimeSpan.Zero, refreshCache: false), cancellationToken).ConfigureAwait(false);
            return response.StatusCode switch
            {
                200 => new ConnectionTestResult(true, "TMDB accepted the credentials."),
                401 => new ConnectionTestResult(false, "TMDB rejected the credentials (HTTP 401)."),
                var status => new ConnectionTestResult(false, string.Create(CultureInfo.InvariantCulture, $"TMDB answered HTTP {status}.")),
            };
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    private static string SeriesPath(int id, string language, string imageLanguages)
        => $"tv/{id}?language={language}&append_to_response=credits,content_ratings,images,keywords,alternative_titles,external_ids&include_image_language={imageLanguages}";

    private static string SeasonPath(int id, int seasonNumber, string language, string imageLanguages)
        => string.Create(CultureInfo.InvariantCulture, $"tv/{id}/season/{seasonNumber}?language={language}&append_to_response=images,external_ids&include_image_language={imageLanguages}");

    /// <summary>
    /// Season and episode details of an ended series no longer change, so they are kept longer.
    /// The series status comes from the cached series details, even on a dashboard refresh,
    /// so refreshing a whole series does not fetch the series once per episode.
    /// </summary>
    private async Task<TimeSpan> EpisodeCacheDurationAsync(int seriesId, string language, string imageLanguages, CancellationToken cancellationToken)
    {
        var series = await GetAsync<TmdbSeries>(SeriesPath(seriesId, language, imageLanguages), _detailsCache, refreshCache: false, cancellationToken).ConfigureAwait(false);
        return series is not null && TmdbMapper.HasEnded(series) ? _endedEpisodeCache : _episodeCache;
    }

    private async Task<T?> GetAsync<T>(string pathAndQuery, TimeSpan cacheDuration, bool refreshCache, CancellationToken cancellationToken)
        where T : class
    {
        var response = await _http.GetAsync(Request(pathAndQuery, cacheDuration, refreshCache), cancellationToken).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case 200:
                try
                {
                    return JsonSerializer.Deserialize<T>(response.Body, _json);
                }
                catch (JsonException)
                {
                    throw new ProviderUnavailableException("TMDB returned a response Jump Start could not read.");
                }

            case 404:
                return null;
            case 401:
                throw new ProviderUnavailableException("TMDB rejected the credentials (HTTP 401). Check the TMDB key in Jump Start settings.") { IsPermanent = true };
            default:
                throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"TMDB answered HTTP {response.StatusCode}."));
        }
    }

    private ProviderRequest Request(string pathAndQuery, TimeSpan cacheDuration, bool refreshCache)
        => new(MetadataSource.Tmdb, pathAndQuery, cacheDuration) { Authorize = Authorize, RefreshCache = refreshCache };

    private void Authorize(HttpRequestMessage message)
    {
        var key = _secrets.GetSecret(SecretKind.TmdbApiKey)
            ?? throw new ProviderUnavailableException("No TMDB API key is stored.") { IsPermanent = true };

        // A v4 read access token is a JWT and goes in a header; a v3 key can only go in the query string.
        if (key.StartsWith("eyJ", StringComparison.Ordinal))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        else
        {
            var relative = message.RequestUri!.OriginalString;
            var separator = relative.Contains('?', StringComparison.Ordinal) ? '&' : '?';
            message.RequestUri = new Uri(relative + separator + "api_key=" + Uri.EscapeDataString(key), UriKind.Relative);
        }
    }
}
