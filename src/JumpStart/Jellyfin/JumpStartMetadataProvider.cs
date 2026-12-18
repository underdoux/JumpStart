using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Models;
using JumpStart.Providers.Http;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Shared implementation of Jump Start's Jellyfin metadata providers: one aggregating provider per item type (ADR-002).
/// Provider failures are logged and return no result, so Jellyfin's other providers still run.
/// </summary>
/// <typeparam name="TItem">The Jellyfin item type.</typeparam>
/// <typeparam name="TLookup">The lookup info type.</typeparam>
public abstract partial class JumpStartMetadataProvider<TItem, TLookup> : IRemoteMetadataProvider<TItem, TLookup>
    where TItem : BaseItem, IHasLookupInfo<TLookup>, new()
    where TLookup : ItemLookupInfo, new()
{
    private readonly IMetadataEnricher _enricher;
    private readonly ArtworkDownloader _downloader;
    private readonly ILibraryManager _libraryManager;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartMetadataProvider{TItem, TLookup}"/> class.
    /// </summary>
    /// <param name="enricher">The aggregation engine.</param>
    /// <param name="downloader">Image downloader for search result thumbnails.</param>
    /// <param name="libraryManager">Jellyfin's library, to read the values an item already has.</param>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="logger">Logger.</param>
    protected JumpStartMetadataProvider(IMetadataEnricher enricher, ArtworkDownloader downloader, ILibraryManager libraryManager, IPluginConfigurationAccessor configuration, ILogger logger)
    {
        _enricher = enricher ?? throw new ArgumentNullException(nameof(enricher));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public string Name => ProviderNames.JumpStart;

    /// <inheritdoc />
    public async Task<MetadataResult<TItem>> GetMetadata(TLookup info, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(info);

        var query = LookupQueryFactory.Create(info);
        try
        {
            var result = await _enricher.EnrichAsync(query, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                return new MetadataResult<TItem>();
            }

            var metadata = JellyfinMapper.ToResult<TItem>(result, query, ProviderNames.JumpStart);
            KeepExistingValues(info, metadata);
            return metadata;
        }
        catch (ProviderUnavailableException ex)
        {
            LogProviderFailed(_logger, query.Kind.ToString(), ex.Message);
            return new MetadataResult<TItem>();
        }
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(TLookup searchInfo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(searchInfo);

        var query = LookupQueryFactory.Create(searchInfo);
        try
        {
            var candidates = await _enricher.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            return candidates.Select(c => ToSearchResult(c)).ToList();
        }
        catch (ProviderUnavailableException ex)
        {
            LogProviderFailed(_logger, query.Kind.ToString(), ex.Message);
            return [];
        }
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _downloader.GetAsync(url, cancellationToken);

    private static RemoteSearchResult ToSearchResult(ScoredCandidate scored)
    {
        var candidate = scored.Candidate;
        var result = new RemoteSearchResult
        {
            Name = candidate.Title,
            ProductionYear = candidate.Year,
            PremiereDate = candidate.PremiereDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ImageUrl = candidate.ImageUrl?.AbsoluteUri,
            SearchProviderName = ProviderNames.JumpStart,
            Overview = string.Create(CultureInfo.InvariantCulture, $"Jump Start confidence {scored.Confidence.Value} ({scored.Confidence.Level}). {candidate.Overview}").Trim(),
        };
        result.SetProviderId(MetadataProvider.Tmdb, candidate.ProviderItemId);
        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start returned no {Kind} metadata because a provider failed: {Reason}")]
    private static partial void LogProviderFailed(ILogger logger, string kind, string reason);

    private void KeepExistingValues(TLookup info, MetadataResult<TItem> metadata)
    {
        if (!_configuration.Current.PreserveExistingMetadata || !info.IsAutomated || string.IsNullOrEmpty(info.Path))
        {
            return;
        }

        if (_libraryManager.FindByPath(info.Path, null) is TItem existing
            && ExistingMetadataKeeper.Applies(preserveExisting: true, info.IsAutomated, existing))
        {
            ExistingMetadataKeeper.KeepFilledFields(metadata, existing, _libraryManager.GetPeople(existing).Count > 0);
        }
    }
}
