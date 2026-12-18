using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using JumpStart.Providers.Http;

namespace JumpStart.Providers.Tvdb;

/// <summary>
/// TheTVDB v4 adapter: series and episode titles, overviews, air dates, runtimes, genres and series status, used
/// after TMDB (episode titles and air dates prefer TheTVDB). It never searches; it looks items up by the TheTVDB ID
/// that TMDB supplies. It needs the user's TheTVDB API key and, for most keys, a subscriber PIN.
/// </summary>
internal sealed class TvdbAdapter : IMetadataSourceAdapter
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://api4.thetvdb.com/");

    private static readonly TimeSpan _cacheDuration = TimeSpan.FromHours(24);
    private static readonly TimeSpan _tokenLifetime = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private readonly ProviderHttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private (string Token, string CredentialHash, DateTimeOffset IssuedAt)? _token;

    public TvdbAdapter(ProviderHttpClient http, ISecretStore secrets, IPluginConfigurationAccessor configuration, ProviderHealthMonitor health, TimeProvider timeProvider)
    {
        _http = http;
        _secrets = secrets;
        _configuration = configuration;
        _health = health;
        _timeProvider = timeProvider;
    }

    public MetadataSource Source => MetadataSource.Tvdb;

    public bool IsConfigured => _configuration.Current.EnableTvdb && _secrets.GetSecret(SecretKind.TvdbApiKey) is not null;

    public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

    public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        // TMDB gives the TheTVDB ID of the series and of each episode, so the episode is the same one TMDB matched,
        // whatever order either site numbers it in.
        return Task.FromResult(kind is MediaKind.Series or MediaKind.Episode ? ids.Tvdb : null);
    }

    public async Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Kind is not (MediaKind.Series or MediaKind.Episode) || providerItemId.Length == 0 || !providerItemId.All(char.IsAsciiDigit))
        {
            return null;
        }

        var collection = query.Kind == MediaKind.Series ? "series" : "episodes";
        var body = await GetAsync($"v4/{collection}/{providerItemId}/extended?meta=translations&short=true", query.RefreshCache, cancellationToken).ConfigureAwait(false);
        var item = body is null ? null : Read<TvdbEnvelope<TvdbItem>>(body)?.Data;
        return item is null ? null : Map(item, query);
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (_secrets.GetSecret(SecretKind.TvdbApiKey) is null)
        {
            return new ConnectionTestResult(false, "No TheTVDB API key is stored.");
        }

        try
        {
            ClearToken();
            await GetTokenAsync(cancellationToken).ConfigureAwait(false);
            return new ConnectionTestResult(true, "TheTVDB accepted the API key.");
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    internal static ProviderRecord Map(TvdbItem item, MediaQuery query)
    {
        // Titles and overviews are taken only in the library's language, so a Japanese series in an English
        // library never gets its Japanese name from here.
        var language = ThreeLetter(query.Language);
        var sameAsOriginal = language is not null && string.Equals(item.OriginalLanguage, language, StringComparison.OrdinalIgnoreCase);
        var name = Translation(item.Translations?.NameTranslations, language, t => t.Name) ?? (sameAsOriginal ? Clean(item.Name) : null);
        var overview = Translation(item.Translations?.OverviewTranslations, language, t => t.Overview) ?? (sameAsOriginal ? Clean(item.Overview) : null);
        var imdb = item.RemoteIds?.FirstOrDefault(r => string.Equals(r.SourceName, "IMDB", StringComparison.OrdinalIgnoreCase))?.Id;
        var status = State(item.Status?.Name);
        var english = string.Equals(language, "eng", StringComparison.Ordinal);

        return new ProviderRecord
        {
            Source = MetadataSource.Tvdb,
            Kind = query.Kind,
            Language = query.Language,
            Ids = new ExternalIds
            {
                Tvdb = item.Id?.ToString(CultureInfo.InvariantCulture),
                Imdb = imdb is not null && ExternalIds.IsValidImdb(imdb) ? imdb : null,
            },
            Title = name,
            Overview = overview,
            PremiereDate = ParseDate(query.Kind == MediaKind.Series ? item.FirstAired : item.Aired),
            EndDate = query.Kind == MediaKind.Series && status == SeriesState.Ended ? ParseDate(item.LastAired) : null,
            RuntimeMinutes = (query.Kind == MediaKind.Series ? item.AverageRuntime : item.Runtime) is int minutes and > 0 ? minutes : null,
            SeriesStatus = query.Kind == MediaKind.Series ? status : SeriesState.Unknown,

            // TheTVDB names genres in English only.
            Genres = english ? item.Genres?.Select(g => Clean(g.Name)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [] : [],
        };
    }

    internal static string? ThreeLetter(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        try
        {
            var code = CultureInfo.GetCultureInfo(language).ThreeLetterISOLanguageName;
            return code.Length == 3 && code != "ivl" ? code : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static string? Translation(List<TvdbTranslation>? translations, string? language, Func<TvdbTranslation, string?> select)
        => language is null ? null : translations?.Where(t => string.Equals(t.Language, language, StringComparison.OrdinalIgnoreCase)).Select(t => Clean(select(t))).FirstOrDefault(v => v is not null);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateOnly? ParseDate(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static SeriesState State(string? status) => status switch
    {
        "Continuing" => SeriesState.Continuing,
        "Ended" => SeriesState.Ended,
        "Upcoming" => SeriesState.Unreleased,
        _ => SeriesState.Unknown,
    };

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

    private static string Hash(string key, string? pin)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key + "\n" + pin)));

    private async Task<string?> GetAsync(string pathAndQuery, bool refreshCache, CancellationToken cancellationToken)
    {
        // A token can expire or be revoked before its time; one fresh sign-in is tried before giving up.
        for (var attempt = 0; ; attempt++)
        {
            var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
            var request = new ProviderRequest(MetadataSource.Tvdb, pathAndQuery, _cacheDuration)
            {
                Authorize = message => message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token),
                RefreshCache = refreshCache,
            };

            var response = await _http.GetAsync(request, cancellationToken).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case 200:
                    return response.Body;
                case 404:
                    return null;
                case 401 when attempt == 0:
                    ClearToken();
                    continue;
                case 401 or 403:
                    _health.ReportFailure(MetadataSource.Tvdb, "access refused");
                    throw new ProviderUnavailableException("TheTVDB refused access. Check the TheTVDB API key and subscriber PIN in Jump Start settings.") { IsPermanent = true };
                default:
                    throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"TheTVDB answered HTTP {response.StatusCode}."));
            }
        }
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        var key = _secrets.GetSecret(SecretKind.TvdbApiKey)
            ?? throw new ProviderUnavailableException("No TheTVDB API key is stored.") { IsPermanent = true };
        var pin = _secrets.GetSecret(SecretKind.TvdbSubscriberPin);
        var credentials = Hash(key, pin);
        lock (_gate)
        {
            // A token belongs to the key and PIN it was issued for; changing either signs in again.
            if (_token is { } current && current.CredentialHash == credentials && _timeProvider.GetUtcNow() - current.IssuedAt < _tokenLifetime)
            {
                return current.Token;
            }
        }

        // The credentials go into the body only when the request is sent; the placeholder body is never cached.
        var login = new ProviderRequest(MetadataSource.Tvdb, "v4/login", TimeSpan.Zero)
        {
            JsonBody = "{}",
            Authorize = message => message.Content = new StringContent(
                JsonSerializer.Serialize(pin is null ? new Dictionary<string, string> { ["apikey"] = key } : new Dictionary<string, string> { ["apikey"] = key, ["pin"] = pin }),
                Encoding.UTF8,
                "application/json"),
        };

        var response = await _http.GetAsync(login, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is 401 or 403)
        {
            _health.ReportFailure(MetadataSource.Tvdb, "sign-in refused");
            throw new ProviderUnavailableException("TheTVDB rejected the API key or subscriber PIN. Check them in Jump Start settings.") { IsPermanent = true };
        }

        var token = response.IsSuccess ? Read<TvdbEnvelope<TvdbLogin>>(response.Body)?.Data?.Token : null;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"TheTVDB sign-in failed (HTTP {response.StatusCode})."));
        }

        lock (_gate)
        {
            _token = (token, credentials, _timeProvider.GetUtcNow());
        }

        return token;
    }

    private void ClearToken()
    {
        lock (_gate)
        {
            _token = null;
        }
    }
}
