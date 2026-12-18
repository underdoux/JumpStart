using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Matching;
using JumpStart.Ratings;
using Microsoft.Extensions.Logging;

namespace JumpStart.Aggregation;

/// <summary>
/// Search → match → fetch → normalize → merge → ratings (docs/ARCHITECTURE.md §4).
/// TMDB is the identity provider: every subject is keyed by its TMDB ID; other providers enrich it.
/// </summary>
public sealed partial class MetadataAggregationEngine : IMetadataEnricher
{
    /// <summary>How many of the best candidates are checked for the episode or the runtime of the file.</summary>
    private const int CheckedCandidates = 3;

    private readonly IReadOnlyList<IMetadataSourceAdapter> _metadataAdapters;
    private readonly IReadOnlyList<IRatingSourceAdapter> _ratingAdapters;
    private readonly IEnrichmentStore _store;
    private readonly IEnrichmentSettingsSource _settings;
    private readonly IMediaLengthReader _lengthReader;
    private readonly ILogger<MetadataAggregationEngine> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataAggregationEngine"/> class.
    /// </summary>
    /// <param name="metadataAdapters">Metadata providers.</param>
    /// <param name="ratingAdapters">Rating providers.</param>
    /// <param name="store">Ratings and provenance store.</param>
    /// <param name="settings">Settings.</param>
    /// <param name="lengthReader">Reads the playing time of a movie file for the runtime signal.</param>
    /// <param name="logger">Logger.</param>
    public MetadataAggregationEngine(
        IEnumerable<IMetadataSourceAdapter> metadataAdapters,
        IEnumerable<IRatingSourceAdapter> ratingAdapters,
        IEnrichmentStore store,
        IEnrichmentSettingsSource settings,
        IMediaLengthReader lengthReader,
        ILogger<MetadataAggregationEngine> logger)
    {
        ArgumentNullException.ThrowIfNull(metadataAdapters);
        ArgumentNullException.ThrowIfNull(ratingAdapters);
        _metadataAdapters = metadataAdapters.ToList();
        _ratingAdapters = ratingAdapters.ToList();
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _lengthReader = lengthReader ?? throw new ArgumentNullException(nameof(lengthReader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var identityAdapter = IdentityAdapter();
        if (identityAdapter is null)
        {
            LogIdentityProviderMissing(_logger);
            return null;
        }

        EpisodeAddress? foundByDate = null;
        if (NamesEpisodeByDateOnly(query))
        {
            foundByDate = await FindEpisodeByDateAsync(identityAdapter, query, cancellationToken).ConfigureAwait(false);
            if (foundByDate is null)
            {
                LogNoEpisodeOnDate(_logger, query.AirDate!.Value);
                return null;
            }

            query = query with { SeasonNumber = foundByDate.SeasonNumber, EpisodeNumber = foundByDate.EpisodeNumber };
        }

        var settings = _settings.Current;
        var identity = await ResolveIdentityAsync(identityAdapter, query, settings, allowSearch: true, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            return null;
        }

        var (tmdbId, confidence, byId, identityRecord) = identity.Value;
        var primary = identityRecord
            ?? await identityAdapter.GetDetailsAsync(tmdbId, query, cancellationToken).ConfigureAwait(false);
        if (primary is null)
        {
            LogDetailsMissing(_logger, query.Kind, tmdbId);
            return null;
        }

        var records = new List<ProviderRecord> { primary };
        var itemIds = primary.Ids.Merge(query.Ids);

        // A provider matched by title shares no ID with TMDB, so it is asked for ratings below, not for metadata;
        // an image-only provider is asked only for artwork.
        var secondaries = _metadataAdapters.Where(a => a.Source != MetadataSource.Tmdb && a.IsConfigured && a is not (ITitleRatingSourceAdapter or IArtworkSourceAdapter)).ToList();
        foreach (var adapter in secondaries)
        {
            var record = await TryAsync(adapter.Source, () => FetchSecondaryAsync(adapter, query, itemIds, cancellationToken)).ConfigureAwait(false);
            if (record is not null)
            {
                records.Add(record);
            }
        }

        var merged = FieldMerger.Merge(primary, records, settings.FieldPriorities, query.Language);
        merged = merged with { Values = merged.Values with { People = LimitCast(merged.Values.People, settings.MaxCastMembers) } };

        var ratings = new List<ProviderRating>(merged.Values.Ratings);

        // A provider already asked for metadata has delivered its ratings with the record; asking again would
        // only spend quota (OMDb allows 1,000 requests a day).
        var alreadyAsked = secondaries.Select(a => a.Source).Append(MetadataSource.Tmdb).ToHashSet();
        foreach (var adapter in _ratingAdapters.Where(a => a.IsConfigured && !alreadyAsked.Contains(a.Source)))
        {
            var extra = adapter is ITitleRatingSourceAdapter byTitle
                ? await TryAsync(adapter.Source, () => byTitle.GetRatingsByTitleAsync(primary, cancellationToken)).ConfigureAwait(false)
                : await TryAsync(adapter.Source, () => adapter.GetRatingsAsync(query.Kind, merged.Values.Ids, cancellationToken)).ConfigureAwait(false);
            ratings.AddRange(extra ?? []);
        }

        // The IMDb ratings file is updated daily and has exact vote counts, so its IMDb rating wins over OMDb's copy.
        var distinctRatings = ratings
            .Where(r => r.IsValid())
            .OrderBy(r => r.Provider == MetadataSource.ImdbDataset ? 0 : 1)
            .DistinctBy(r => r.Source)
            .ToList();
        var unified = UnifiedScoreCalculator.Calculate(distinctRatings, settings.UnifiedScore);
        var subjectKey = query.SubjectKey(tmdbId);

        await _store.SaveEnrichmentAsync(subjectKey, distinctRatings, merged.Provenance, cancellationToken).ConfigureAwait(false);

        return new EnrichmentResult
        {
            SubjectKey = subjectKey,
            Confidence = confidence,
            IdentifiedById = byId,
            EpisodeFoundByDate = foundByDate,
            Metadata = merged,
            Ratings = distinctRatings,
            UnifiedScore = unified,
            CommunityRating = RatingSelector.SelectCommunityRating(distinctRatings, unified, [.. settings.CommunityRating]),
            CriticRating = RatingSelector.SelectCriticRating(distinctRatings, [.. settings.CriticRating]),
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var adapter = IdentityAdapter();
        if (adapter is null || query.Kind is not (MediaKind.Movie or MediaKind.Series))
        {
            return [];
        }

        var byId = await ResolveByIdAsync(adapter, query, cancellationToken).ConfigureAwait(false);
        if (byId is not null)
        {
            var (id, record) = byId.Value;
            var candidate = new MatchCandidate(MetadataSource.Tmdb, id, record.Title ?? query.Title ?? id)
            {
                OriginalTitle = record.OriginalTitle,
                Year = record.Year,
                PremiereDate = record.PremiereDate,
                Overview = record.Overview,
                ImageUrl = record.Artwork.FirstOrDefault(a => a.Kind == ArtworkKind.Primary)?.Url,
            };
            return [new ScoredCandidate(candidate, new ConfidenceScore(MediaIdentificationEngine.VerifiedIdConfidence), ["verified external ID +100"])];
        }

        if (string.IsNullOrWhiteSpace(query.Title))
        {
            return [];
        }

        var candidates = await adapter.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        return MediaIdentificationEngine.Rank(query, candidates);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var adapter = IdentityAdapter();
        if (adapter is null)
        {
            return [];
        }

        if (NamesEpisodeByDateOnly(query))
        {
            var found = await FindEpisodeByDateAsync(adapter, query, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return [];
            }

            query = query with { SeasonNumber = found.SeasonNumber, EpisodeNumber = found.EpisodeNumber };
        }

        var identity = await ResolveIdentityAsync(adapter, query, _settings.Current, allowSearch: false, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            return [];
        }

        var record = identity.Value.Record
            ?? await adapter.GetDetailsAsync(identity.Value.TmdbId, query, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return [];
        }

        // TMDB's images come first; extra providers add kinds TMDB lacks (banners, clear art, discs) and more choice.
        var artwork = new List<ArtworkCandidate>(record.Artwork);
        var ids = record.Ids.Merge(query.Ids);
        foreach (var extra in _metadataAdapters.OfType<IArtworkSourceAdapter>().Where(a => a.IsConfigured))
        {
            artwork.AddRange(await TryAsync(extra.Source, () => extra.GetArtworkAsync(query.Kind, ids, cancellationToken)).ConfigureAwait(false) ?? []);
        }

        return artwork.DistinctBy(a => a.Url).ToList();
    }

    private static List<PersonCredit> LimitCast(IReadOnlyList<PersonCredit> people, int maxActors)
    {
        var actors = 0;
        return people.Where(p => p.Role != PersonRole.Actor || ++actors <= maxActors).ToList();
    }

    private static string LookupKey(MediaQuery query)
        => query.Path ?? string.Create(CultureInfo.InvariantCulture, $"{query.Kind}|{TitleNormalizer.Normalize(query.Title)}|{query.Year}");

    /// <summary>
    /// Gets a value indicating whether an episode is named only by the day it aired, so its number has to be
    /// looked up by that date first.
    /// </summary>
    private static bool NamesEpisodeByDateOnly(MediaQuery query)
        => query.Kind == MediaKind.Episode && query.EpisodeNumber is null && query.AirDate is not null;

    /// <summary>
    /// Finds the season and episode of an episode named by date. Returns null when the provider cannot look up
    /// by date, the series is not known, or not exactly one episode aired that day.
    /// </summary>
    private static async Task<EpisodeAddress?> FindEpisodeByDateAsync(IMetadataSourceAdapter adapter, MediaQuery query, CancellationToken cancellationToken)
    {
        if (adapter is not IEpisodeDateLookup dates || query.AirDate is not DateOnly airDate)
        {
            return null;
        }

        var seriesId = query.SeriesIds.Tmdb
            ?? await adapter.FindIdAsync(MediaKind.Series, query.SeriesIds, cancellationToken).ConfigureAwait(false);
        return seriesId is null ? null : await dates.FindEpisodeByAirDateAsync(seriesId, airDate, query, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// For a series looked up for an episode file, asks the provider whether each of the best candidates has
    /// the file's season and episode, or, for a file named by date, one episode on that day. Returns false when
    /// the query names no episode.
    /// </summary>
    private static async Task<bool> CheckEpisodeAsync(
        IMetadataSourceAdapter adapter,
        MediaQuery query,
        IReadOnlyList<ScoredCandidate> ranked,
        Dictionary<string, CandidateChecks> checks,
        CancellationToken cancellationToken)
    {
        var byNumber = query.SeasonNumber is not null && query.EpisodeNumber is not null;
        var dates = byNumber || query.AirDate is null ? null : adapter as IEpisodeDateLookup;
        if (query.Kind != MediaKind.Series || ranked.Count == 0 || (!byNumber && dates is null))
        {
            return false;
        }

        var episodeQuery = query with { Kind = MediaKind.Episode };
        foreach (var scored in ranked.Take(CheckedCandidates))
        {
            var id = scored.Candidate.ProviderItemId;
            var found = dates is null
                ? await adapter.GetDetailsAsync(id, episodeQuery, cancellationToken).ConfigureAwait(false) is not null
                : await dates.FindEpisodeByAirDateAsync(id, query.AirDate!.Value, query, cancellationToken).ConfigureAwait(false) is not null;
            checks[id] = (checks.GetValueOrDefault(id) ?? new CandidateChecks()) with { EpisodeFound = found };
        }

        return true;
    }

    /// <summary>
    /// When the search alone is not confident, reads the other titles (regional, translated, former) of each of the
    /// best candidates, so a file named by one of them is still recognized. Returns false when nothing was read.
    /// </summary>
    private static async Task<bool> CheckAlternativeTitlesAsync(
        IMetadataSourceAdapter adapter,
        MediaQuery query,
        IReadOnlyList<ScoredCandidate> ranked,
        Dictionary<string, CandidateChecks> checks,
        int minimumConfidence,
        CancellationToken cancellationToken)
    {
        if (query.Kind is not (MediaKind.Movie or MediaKind.Series)
            || ranked.Count == 0
            || ranked[0].Confidence.Value >= minimumConfidence)
        {
            return false;
        }

        var any = false;
        foreach (var scored in ranked.Take(CheckedCandidates))
        {
            var id = scored.Candidate.ProviderItemId;
            var record = await adapter.GetDetailsAsync(id, query, cancellationToken).ConfigureAwait(false);
            if (record is { AlternativeTitles.Count: > 0 })
            {
                checks[id] = (checks.GetValueOrDefault(id) ?? new CandidateChecks()) with { AlternativeTitles = record.AlternativeTitles };
                any = true;
            }
        }

        return any;
    }

    private static async Task<(string Id, ProviderRecord Record)?> ResolveByIdAsync(IMetadataSourceAdapter adapter, MediaQuery query, CancellationToken cancellationToken)
    {
        // A TMDB ID counts only after TMDB confirms it exists; an unknown ID falls through to the other IDs.
        if (query.Ids.Tmdb is string tmdbId)
        {
            var record = await adapter.GetDetailsAsync(tmdbId, query, cancellationToken).ConfigureAwait(false);
            if (record is not null)
            {
                return (tmdbId, record);
            }
        }

        var others = query.Ids with { Tmdb = null };
        if (others.IsEmpty)
        {
            return null;
        }

        var found = await adapter.FindIdAsync(query.Kind, others, cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        var details = await adapter.GetDetailsAsync(found, query, cancellationToken).ConfigureAwait(false);
        return details is null ? null : (found, details);
    }

    private static async Task<ProviderRecord?> FetchSecondaryAsync(IMetadataSourceAdapter adapter, MediaQuery query, ExternalIds itemIds, CancellationToken cancellationToken)
    {
        var id = await adapter.FindIdAsync(query.Kind, itemIds, cancellationToken).ConfigureAwait(false);
        return id is null ? null : await adapter.GetDetailsAsync(id, query, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Jump Start skipped an item: TMDB is not configured")]
    private static partial void LogIdentityProviderMissing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jump Start could not identify a {Kind} confidently (best {Confidence}, needs {Minimum}); recorded for review")]
    private static partial void LogNeedsReview(ILogger logger, MediaKind kind, int confidence, int minimum);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jump Start could not find one episode that aired on {AirDate}")]
    private static partial void LogNoEpisodeOnDate(ILogger logger, DateOnly airDate);

    [LoggerMessage(Level = LogLevel.Information, Message = "TMDB has no {Kind} details for ID {TmdbId}")]
    private static partial void LogDetailsMissing(ILogger logger, MediaKind kind, string tmdbId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Source} failed and was skipped for this item: {Reason}")]
    private static partial void LogSecondaryFailed(ILogger logger, MetadataSource source, string reason);

    private IMetadataSourceAdapter? IdentityAdapter()
        => _metadataAdapters.FirstOrDefault(a => a.Source == MetadataSource.Tmdb && a.IsConfigured);

    private async Task<(string TmdbId, ConfidenceScore Confidence, bool ById, ProviderRecord? Record)?> ResolveIdentityAsync(
        IMetadataSourceAdapter adapter,
        MediaQuery query,
        EnrichmentSettings settings,
        bool allowSearch,
        CancellationToken cancellationToken)
    {
        var verified = new ConfidenceScore(MediaIdentificationEngine.VerifiedIdConfidence);

        if (query.Kind is MediaKind.Season or MediaKind.Episode)
        {
            // Seasons and episodes inherit the identity of their series; Jellyfin passes the series IDs.
            if (query.SeasonNumber is null || (query.Kind == MediaKind.Episode && query.EpisodeNumber is null))
            {
                return null;
            }

            var seriesId = query.SeriesIds.Tmdb
                ?? await adapter.FindIdAsync(MediaKind.Series, query.SeriesIds, cancellationToken).ConfigureAwait(false);
            return seriesId is null ? null : (seriesId, verified, true, null);
        }

        var byId = await ResolveByIdAsync(adapter, query, cancellationToken).ConfigureAwait(false);
        if (byId is not null)
        {
            return (byId.Value.Id, verified, true, byId.Value.Record);
        }

        if (!allowSearch || string.IsNullOrWhiteSpace(query.Title))
        {
            return null;
        }

        var candidates = await adapter.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        var checks = new Dictionary<string, CandidateChecks>(StringComparer.Ordinal);
        var ranked = MediaIdentificationEngine.Rank(query, candidates);
        if (await CheckEpisodeAsync(adapter, query, ranked, checks, cancellationToken).ConfigureAwait(false))
        {
            ranked = MediaIdentificationEngine.Rank(query, candidates, checks);
        }

        if (await CheckAlternativeTitlesAsync(adapter, query, ranked, checks, settings.MinimumConfidence, cancellationToken).ConfigureAwait(false))
        {
            ranked = MediaIdentificationEngine.Rank(query, candidates, checks);
        }

        if (await CheckRuntimeAsync(adapter, query, ranked, checks, settings.MinimumConfidence, cancellationToken).ConfigureAwait(false))
        {
            ranked = MediaIdentificationEngine.Rank(query, candidates, checks);
        }

        var best = ranked.Count > 0 ? ranked[0] : null;
        var matched = best is not null && best.Confidence.Value >= settings.MinimumConfidence;

        await _store.SaveIdentificationAsync(
            new IdentificationOutcome
            {
                LookupKey = LookupKey(query),
                Kind = query.Kind,
                QueryTitle = query.Title,
                QueryYear = query.Year,
                Matched = matched,
                SubjectKey = matched ? query.SubjectKey(best!.Candidate.ProviderItemId) : null,
                Confidence = best?.Confidence.Value ?? 0,
                Candidates = ranked.Take(10).ToList(),
            },
            cancellationToken).ConfigureAwait(false);

        if (!matched)
        {
            LogNeedsReview(_logger, query.Kind, best?.Confidence.Value ?? 0, settings.MinimumConfidence);
            return null;
        }

        return (best!.Candidate.ProviderItemId, best.Confidence, false, null);
    }

    /// <summary>
    /// When the search alone is not confident about a movie file, reads the file's playing time and the runtime of
    /// each of the best candidates. Returns false when nothing was compared.
    /// </summary>
    private async Task<bool> CheckRuntimeAsync(
        IMetadataSourceAdapter adapter,
        MediaQuery query,
        IReadOnlyList<ScoredCandidate> ranked,
        Dictionary<string, CandidateChecks> checks,
        int minimumConfidence,
        CancellationToken cancellationToken)
    {
        if (!query.CompareRuntime
            || query.Kind != MediaKind.Movie
            || string.IsNullOrEmpty(query.Path)
            || ranked.Count == 0
            || ranked[0].Confidence.Value >= minimumConfidence)
        {
            return false;
        }

        var length = await _lengthReader.ReadAsync(query.Path, cancellationToken).ConfigureAwait(false);
        if (length is not TimeSpan fileLength || fileLength <= TimeSpan.Zero)
        {
            return false;
        }

        foreach (var scored in ranked.Take(CheckedCandidates))
        {
            var id = scored.Candidate.ProviderItemId;
            var record = await adapter.GetDetailsAsync(id, query, cancellationToken).ConfigureAwait(false);
            checks[id] = (checks.GetValueOrDefault(id) ?? new CandidateChecks()) with { FileLength = fileLength, RuntimeMinutes = record?.RuntimeMinutes };
        }

        return true;
    }

    private async Task<T?> TryAsync<T>(MetadataSource source, Func<Task<T>> action)
        where T : class?
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (ProviderUnavailableException ex)
        {
            // A secondary provider failing must not lose the data the others delivered.
            LogSecondaryFailed(_logger, source, ex.Message);
            return default;
        }
    }
}
