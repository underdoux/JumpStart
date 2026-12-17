using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;

namespace JumpStart.Providers.ImdbDataset;

/// <summary>
/// IMDb ratings from the imported ratings file. Needs no key and makes no network request: the lookup is a single
/// row in the plugin database.
/// </summary>
internal sealed class ImdbDatasetRatingAdapter : IRatingSourceAdapter
{
    private readonly IImdbRatingStore _store;
    private readonly IPluginConfigurationAccessor _configuration;

    public ImdbDatasetRatingAdapter(IImdbRatingStore store, IPluginConfigurationAccessor configuration)
    {
        _store = store;
        _configuration = configuration;
    }

    public MetadataSource Source => MetadataSource.ImdbDataset;

    public bool IsConfigured => _configuration.Current.EnableImdbDataset;

    public async Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (kind == MediaKind.Season || ids.Imdb is null)
        {
            return [];
        }

        var row = await _store.FindAsync(ids.Imdb, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return [];
        }

        var rating = new ProviderRating(RatingSource.Imdb, MetadataSource.ImdbDataset, row.Value.Rating, 10)
        {
            Votes = row.Value.Votes,
            Url = new Uri("https://www.imdb.com/title/" + ids.Imdb + "/"),
        };
        return rating.IsValid() ? [rating] : [];
    }
}
