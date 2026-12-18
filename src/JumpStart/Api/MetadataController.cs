using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using JumpStart.Jellyfin;
using JumpStart.Ratings;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JumpStart.Api;

/// <summary>
/// Administrator-only API for metadata providers and ratings.
/// </summary>
[ApiController]
[Route("JumpStart")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class MetadataController : ControllerBase
{
    /// <summary>The most items <see cref="FillMissingArtwork"/> queues in one request.</summary>
    public const int MaxArtworkItems = 200;

    /// <summary>The most items <see cref="SearchItems"/> returns.</summary>
    public const int MaxSearchResults = 20;

    /// <summary>The most incomplete items <see cref="GetMetadataQuality"/> lists.</summary>
    public const int MaxQualityItems = 200;

    /// <summary>How many incomplete items <see cref="GetMetadataQuality"/> lists when no limit is given.</summary>
    public const int DefaultQualityItems = 50;

    private readonly IReadOnlyList<IMetadataSourceAdapter> _adapters;
    private readonly ProviderHealthMonitor _health;
    private readonly IEnrichmentStore _store;
    private readonly IEnrichmentSettingsSource _settings;
    private readonly ILibraryManager _libraryManager;
    private readonly IMissingArtworkRefresher _artworkQueue;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataController"/> class.
    /// </summary>
    /// <param name="adapters">Metadata providers.</param>
    /// <param name="health">Provider health.</param>
    /// <param name="store">Ratings and provenance store.</param>
    /// <param name="settings">Enrichment settings.</param>
    /// <param name="libraryManager">Jellyfin library.</param>
    /// <param name="artworkQueue">Queues refreshes that fill missing images.</param>
    public MetadataController(
        IEnumerable<IMetadataSourceAdapter> adapters,
        ProviderHealthMonitor health,
        IEnrichmentStore store,
        IEnrichmentSettingsSource settings,
        ILibraryManager libraryManager,
        IMissingArtworkRefresher artworkQueue)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        _adapters = adapters.ToList();
        _health = health;
        _store = store;
        _settings = settings;
        _libraryManager = libraryManager;
        _artworkQueue = artworkQueue;
    }

    /// <summary>
    /// Lists metadata providers with their configuration and health.
    /// </summary>
    /// <returns>One entry per provider.</returns>
    [HttpGet("Providers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<ProviderStatusResponse>> GetProviders()
    {
        var health = _health.Snapshot().ToDictionary(h => h.Source);
        return _adapters
            .Select(a =>
            {
                health.TryGetValue(a.Source, out var h);
                return new ProviderStatusResponse
                {
                    Source = a.Source,
                    Configured = a.IsConfigured,
                    LastSuccess = h?.LastSuccess,
                    LastFailure = h?.LastFailure,
                    LastError = h?.LastError,
                    BlockedUntil = h?.BlockedUntil,
                };
            })
            .ToList();
    }

    /// <summary>
    /// Tests a provider's stored credentials with one request.
    /// </summary>
    /// <param name="source">Provider name, such as <c>Tmdb</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    [HttpPost("Providers/{source}/Test")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConnectionTestResult>> TestProvider([FromRoute] string source, CancellationToken cancellationToken)
    {
        var adapter = Enum.TryParse<MetadataSource>(source, ignoreCase: true, out var parsed) && !int.TryParse(source, out _)
            ? _adapters.FirstOrDefault(a => a.Source == parsed)
            : null;
        if (adapter is null)
        {
            return NotFound();
        }

        return await adapter.TestConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds movies, series, seasons and episodes whose name contains the search text, for the dashboard's ratings lookup.
    /// </summary>
    /// <param name="search">At least two characters of the item name.</param>
    /// <returns>At most <see cref="MaxSearchResults"/> items ordered by name; empty for a shorter search.</returns>
    [HttpGet("Items")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<ItemSearchResult>> SearchItems([FromQuery] string? search)
    {
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < 2)
        {
            return Array.Empty<ItemSearchResult>();
        }

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            NameContains = text,
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            Limit = MaxSearchResults,
            OrderBy = [(ItemSortBy.SortName, SortOrder.Ascending)],
        });

        return items
            .Take(MaxSearchResults)
            .Select(item => new ItemSearchResult
            {
                Id = item.Id,
                Name = item.Name ?? string.Empty,
                Kind = item.GetBaseItemKind().ToString(),
                Year = item.ProductionYear,
                SeriesName = (item as IHasSeries)?.SeriesName,
            })
            .ToArray();
    }

    /// <summary>
    /// Scores how complete the metadata of the library's movies, series and episodes is, and lists the least complete items.
    /// </summary>
    /// <param name="kind">Only score this kind: <c>Movie</c>, <c>Series</c> or <c>Episode</c>. All three when empty.</param>
    /// <param name="limit">How many incomplete items to list, 1 to <see cref="MaxQualityItems"/>; <see cref="DefaultQualityItems"/> when empty.</param>
    /// <returns>The totals and the incomplete items with the lowest scores first; 400 for an unknown kind.</returns>
    [HttpGet("Metadata/Quality")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<MetadataQualityResponse> GetMetadataQuality([FromQuery] string? kind, [FromQuery] int? limit)
    {
        if (!TryParseKinds(kind, out var kinds))
        {
            return BadRequest(UnknownKind());
        }

        var take = Math.Clamp(limit ?? DefaultQualityItems, 1, MaxQualityItems);
        var scored = ScoreLibrary(kinds);
        var incomplete = scored.Where(s => s.Result.Score < 100).ToList();
        return new MetadataQualityResponse
        {
            Total = scored.Count,
            Complete = scored.Count - incomplete.Count,
            Incomplete = incomplete.Count,
            MissingArtwork = incomplete.Count(s => MissesArtwork(s.Result)),
            Average = scored.Count == 0 ? null : Math.Round(scored.Average(s => s.Result.Score), 1, MidpointRounding.AwayFromZero),
            Items = ReportOrder(incomplete)
                .Take(take)
                .Select(s => new MetadataQualityItem
                {
                    Id = s.Item.Id,
                    Name = s.Item.Name ?? string.Empty,
                    Kind = s.Kind.ToString(),
                    Year = s.Item.ProductionYear,
                    SeriesName = (s.Item as IHasSeries)?.SeriesName,
                    SeasonNumber = s.Kind == MediaKind.Episode ? s.Item.ParentIndexNumber : null,
                    EpisodeNumber = s.Kind == MediaKind.Episode ? s.Item.IndexNumber : null,
                    Score = s.Result.Score,
                    Missing = s.Result.Missing,
                })
                .ToArray(),
        };
    }

    /// <summary>
    /// Asks Jellyfin's image providers for the posters, backdrops and logos that items lack.
    /// Existing images and metadata are not replaced, and no media file moves.
    /// </summary>
    /// <param name="kind">Only these items: <c>Movie</c>, <c>Series</c> or <c>Episode</c>. All three when empty.</param>
    /// <param name="approved">Must be <see langword="true"/>: the administrator confirmed on the dashboard.</param>
    /// <returns>How many items were queued and how many still lack images; 400 for an unknown kind; 409 without approval.</returns>
    [HttpPost("Metadata/Artwork/FillMissing")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<ArtworkRefreshResponse> FillMissingArtwork([FromQuery] string? kind, [FromQuery] bool approved)
    {
        if (!TryParseKinds(kind, out var kinds))
        {
            return BadRequest(UnknownKind());
        }

        if (!approved)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Fetching images needs confirmation.",
                Detail = "Confirm before Jump Start asks Jellyfin for missing images.",
            });
        }

        var missing = ReportOrder(ScoreLibrary(kinds).Where(s => MissesArtwork(s.Result))).ToList();
        var queued = missing.Take(MaxArtworkItems).ToList();
        foreach (var entry in queued)
        {
            _artworkQueue.QueueMissingImages(entry.Item.Id);
        }

        return new ArtworkRefreshResponse
        {
            Queued = queued.Count,
            Remaining = missing.Count - queued.Count,
        };
    }

    /// <summary>
    /// Gets the stored ratings, Unified Score and field provenance of a library item.
    /// </summary>
    /// <param name="itemId">The Jellyfin item ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ratings, or 404 if the item does not exist or Jump Start has no data for it.</returns>
    [HttpGet("Items/{itemId}/Ratings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ItemRatingsResponse>> GetItemRatings([FromRoute] Guid itemId, CancellationToken cancellationToken)
    {
        var item = _libraryManager.GetItemById(itemId);
        var subject = item is null ? null : SubjectKeys.ForItem(item);
        var stored = subject is null ? null : await _store.GetEnrichmentAsync(subject, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return NotFound();
        }

        return new ItemRatingsResponse
        {
            SubjectKey = subject!,
            Ratings = stored.Ratings,
            UnifiedScore = UnifiedScoreCalculator.Calculate(stored.Ratings, _settings.Current.UnifiedScore),
            Provenance = stored.Provenance,
            LockedFields = LockedFieldKeys(item!),
            ItemLocked = item!.IsLocked,
            UpdatedAt = stored.UpdatedAt,
        };
    }

    private static bool TryParseKinds(string? kind, out BaseItemKind[] kinds)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            kinds = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode];
            return true;
        }

        if (Enum.TryParse<MediaKind>(kind.Trim(), ignoreCase: true, out var parsed) && !int.TryParse(kind, out _) && parsed != MediaKind.Season)
        {
            kinds = [parsed switch
            {
                MediaKind.Movie => BaseItemKind.Movie,
                MediaKind.Series => BaseItemKind.Series,
                _ => BaseItemKind.Episode,
            }];
            return true;
        }

        kinds = [];
        return false;
    }

    private static ProblemDetails UnknownKind()
        => new() { Title = "Unknown item kind.", Detail = "Use Movie, Series or Episode." };

    /// <summary>
    /// Maps the fields Jellyfin keeps locked on an item to Jump Start's field keys. A locked item keeps every field.
    /// </summary>
    private static MetadataFieldKey[] LockedFieldKeys(BaseItem item)
    {
        if (item.IsLocked)
        {
            return Enum.GetValues<MetadataFieldKey>();
        }

        return (item.LockedFields ?? [])
            .Select(field => field switch
            {
                MetadataField.Name => MetadataFieldKey.Title,
                MetadataField.Overview => MetadataFieldKey.Overview,
                MetadataField.Runtime => MetadataFieldKey.Runtime,
                MetadataField.Genres => MetadataFieldKey.Genres,
                MetadataField.Studios => MetadataFieldKey.Studios,
                MetadataField.ProductionLocations => MetadataFieldKey.ProductionLocations,
                MetadataField.OfficialRating => MetadataFieldKey.OfficialRating,
                MetadataField.Cast => MetadataFieldKey.People,
                MetadataField.Tags => MetadataFieldKey.Tags,
                _ => (MetadataFieldKey?)null,
            })
            .OfType<MetadataFieldKey>()
            .Distinct()
            .Order()
            .ToArray();
    }

    private static bool MissesArtwork(MetadataQualityResult result)
        => result.Missing.Any(check => check is QualityCheck.PrimaryImage or QualityCheck.Backdrop or QualityCheck.Logo);

    private static IOrderedEnumerable<(BaseItem Item, MediaKind Kind, MetadataQualityResult Result)> ReportOrder(
        IEnumerable<(BaseItem Item, MediaKind Kind, MetadataQualityResult Result)> scored)
        => scored
            .OrderBy(s => s.Result.Score)
            .ThenBy(s => (s.Item as IHasSeries)?.SeriesName ?? s.Item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Item.ParentIndexNumber)
            .ThenBy(s => s.Item.IndexNumber);

    private List<(BaseItem Item, MediaKind Kind, MetadataQualityResult Result)> ScoreLibrary(BaseItemKind[] kinds)
    {
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = kinds,
            IsVirtualItem = false,
            Recursive = true,
        });

        var scored = new List<(BaseItem Item, MediaKind Kind, MetadataQualityResult Result)>();
        foreach (var item in items)
        {
            if (MetadataQualityReader.KindOf(item) is MediaKind itemKind
                && MetadataQualityCalculator.Calculate(itemKind, MetadataQualityReader.Read(item)) is { } result)
            {
                scored.Add((item, itemKind, result));
            }
        }

        return scored;
    }
}
