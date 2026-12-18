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
    /// <summary>The most items <see cref="SearchItems"/> returns.</summary>
    public const int MaxSearchResults = 20;

    private readonly IReadOnlyList<IMetadataSourceAdapter> _adapters;
    private readonly ProviderHealthMonitor _health;
    private readonly IEnrichmentStore _store;
    private readonly IEnrichmentSettingsSource _settings;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataController"/> class.
    /// </summary>
    /// <param name="adapters">Metadata providers.</param>
    /// <param name="health">Provider health.</param>
    /// <param name="store">Ratings and provenance store.</param>
    /// <param name="settings">Enrichment settings.</param>
    /// <param name="libraryManager">Jellyfin library.</param>
    public MetadataController(
        IEnumerable<IMetadataSourceAdapter> adapters,
        ProviderHealthMonitor health,
        IEnrichmentStore store,
        IEnrichmentSettingsSource settings,
        ILibraryManager libraryManager)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        _adapters = adapters.ToList();
        _health = health;
        _store = store;
        _settings = settings;
        _libraryManager = libraryManager;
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
            UpdatedAt = stored.UpdatedAt,
        };
    }
}
