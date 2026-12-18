using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

namespace JumpStart.Providers.AniList;

/// <summary>
/// AniList adapter: the AniList average score (0–100) for anime movies and series. AniList shares no ID with TMDB, so
/// the title TMDB identified is searched by its original and its translated name, and a score is used only when exactly
/// one AniList entry of the same kind, started within a year of TMDB's date, carries one of those names. It needs no
/// key; AniList currently allows 30 requests a minute, so answers are cached for a week.
/// </summary>
internal sealed class AniListAdapter : IMetadataSourceAdapter, ITitleRatingSourceAdapter
{
    /// <summary>The API base address.</summary>
    public static readonly Uri BaseAddress = new("https://graphql.anilist.co/");

    private const string SearchQuery =
        "query ($search: String, $formats: [MediaFormat], $from: FuzzyDateInt, $to: FuzzyDateInt) { "
        + "Page(perPage: 10) { media(search: $search, type: ANIME, format_in: $formats, startDate_greater: $from, startDate_lesser: $to) { "
        + "id format averageScore title { romaji english native } synonyms startDate { year } stats { scoreDistribution { amount } } } } }";

    private static readonly TimeSpan _cacheDuration = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };
    private static readonly string[] _movieFormats = ["MOVIE"];
    private static readonly string[] _seriesFormats = ["TV", "TV_SHORT", "ONA"];

    // Japanese anime, Chinese donghua and Korean animation are on AniList; other originals are not looked up.
    private static readonly HashSet<string> _languages = new(StringComparer.OrdinalIgnoreCase) { "ja", "zh", "ko" };

    private readonly ProviderHttpClient _http;
    private readonly IPluginConfigurationAccessor _configuration;

    public AniListAdapter(ProviderHttpClient http, IPluginConfigurationAccessor configuration)
    {
        _http = http;
        _configuration = configuration;
    }

    public MetadataSource Source => MetadataSource.AniList;

    public bool IsConfigured => _configuration.Current.EnableAniList;

    public Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<MatchCandidate>>([]);

    public Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null); // No shared ID; see GetRatingsByTitleAsync.

    public Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken)
        => Task.FromResult<ProviderRecord?>(null);

    public Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ProviderRating>>([]);

    public async Task<IReadOnlyList<ProviderRating>> GetRatingsByTitleAsync(ProviderRecord title, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (title.Kind is not (MediaKind.Movie or MediaKind.Series)
            || title.Year is not int year
            || title.OriginalLanguage is null
            || !_languages.Contains(title.OriginalLanguage))
        {
            return [];
        }

        var names = new[] { title.OriginalTitle, title.Title }
            .Select(n => n?.Trim())
            .Where(n => !string.IsNullOrEmpty(n) && Normalize(n).Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var formats = title.Kind == MediaKind.Movie ? _movieFormats : _seriesFormats;

        foreach (var name in names)
        {
            var found = await SearchAsync(name!, formats, year, cancellationToken).ConfigureAwait(false);
            var match = Match(found, names!, year);
            if (match is not null)
            {
                return Rating(match);
            }
        }

        return [];
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await PostAsync("{\"query\":\"query { Media(id: 1, type: ANIME) { id } }\"}", TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            return response?.Data?.Media?.Id == 1
                ? new ConnectionTestResult(true, "AniList answered.")
                : new ConnectionTestResult(false, "AniList answered, but without the expected title.");
        }
        catch (ProviderUnavailableException ex)
        {
            return new ConnectionTestResult(false, ex.Message);
        }
    }

    /// <summary>Picks the one entry that carries one of the names, preferring the exact start year; null when unsure.</summary>
    /// <param name="media">Search results.</param>
    /// <param name="names">The title's names.</param>
    /// <param name="year">The year TMDB gives.</param>
    /// <returns>The entry, or null.</returns>
    internal static AniListMedia? Match(IReadOnlyList<AniListMedia> media, IReadOnlyList<string> names, int year)
    {
        var wanted = names.Select(Normalize).Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);
        var named = media
            .Where(m => m.StartDate?.Year is int start && Math.Abs(start - year) <= 1)
            .Where(m => Names(m).Any(wanted.Contains))
            .DistinctBy(m => m.Id)
            .ToList();
        if (named.Count == 1)
        {
            return named[0];
        }

        var sameYear = named.Where(m => m.StartDate!.Year == year).ToList();
        return sameYear.Count == 1 ? sameYear[0] : null;
    }

    internal static IReadOnlyList<ProviderRating> Rating(AniListMedia media)
    {
        if (media.AverageScore is not int score)
        {
            return [];
        }

        var votes = media.Stats?.ScoreDistribution.Sum(s => s.Amount);
        var rating = new ProviderRating(RatingSource.AniList, MetadataSource.AniList, score, 100)
        {
            Votes = votes > 0 ? votes : null,
            Url = new Uri(string.Create(CultureInfo.InvariantCulture, $"https://anilist.co/anime/{media.Id}")),
        };
        return rating.IsValid() ? [rating] : [];
    }

    /// <summary>Lower-case letters and digits only, after Unicode compatibility folding, so punctuation and width do not matter.</summary>
    /// <param name="name">A title.</param>
    /// <returns>The comparable form; empty when nothing is left.</returns>
    internal static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    private static IEnumerable<string> Names(AniListMedia media)
        => new[] { media.Title?.Romaji, media.Title?.English, media.Title?.Native }
            .Concat(media.Synonyms)
            .Select(Normalize)
            .Where(n => n.Length > 0);

    private static AniListResponse? Read(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<AniListResponse>(body, _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<AniListMedia>> SearchAsync(string name, string[] formats, int year, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new
        {
            query = SearchQuery,
            variables = new { search = name, formats, from = ((year - 1) * 10000) - 1, to = (year + 2) * 10000 },
        });
        var response = await PostAsync(body, _cacheDuration, cancellationToken).ConfigureAwait(false);
        return response?.Data?.Page?.Media ?? [];
    }

    private async Task<AniListResponse?> PostAsync(string body, TimeSpan cacheDuration, CancellationToken cancellationToken)
    {
        var request = new ProviderRequest(MetadataSource.AniList, string.Empty, cacheDuration)
        {
            JsonBody = body,
            IsCacheable = b => Read(b)?.Data is not null,
        };

        var response = await _http.GetAsync(request, cancellationToken).ConfigureAwait(false);
        var parsed = Read(response.Body);
        if (response.StatusCode == 200 && parsed?.Data is not null)
        {
            return parsed;
        }

        if (response.StatusCode == 404)
        {
            return null;
        }

        throw new ProviderUnavailableException(string.Create(CultureInfo.InvariantCulture, $"AniList answered HTTP {response.StatusCode}."));
    }
}
