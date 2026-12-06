using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Ratings;

namespace JumpStart.Configuration;

/// <summary>
/// Builds <see cref="EnrichmentSettings"/> from the current plugin configuration.
/// </summary>
public sealed class EnrichmentSettingsSource : IEnrichmentSettingsSource
{
    private readonly IPluginConfigurationAccessor _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="EnrichmentSettingsSource"/> class.
    /// </summary>
    /// <param name="configuration">Configuration accessor.</param>
    public EnrichmentSettingsSource(IPluginConfigurationAccessor configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    /// <inheritdoc />
    public EnrichmentSettings Current => From(_configuration.Current);

    /// <summary>
    /// Converts a configuration.
    /// </summary>
    /// <param name="c">A normalized configuration.</param>
    /// <returns>The settings.</returns>
    public static EnrichmentSettings From(PluginConfiguration c)
    {
        ArgumentNullException.ThrowIfNull(c);

        return new EnrichmentSettings
        {
            MinimumConfidence = c.MetadataMinimumConfidence,
            MaxCastMembers = c.MaxCastMembers,
            CommunityRating = [c.CommunityRatingSource, c.CommunityRatingFallback],
            CriticRating = [c.CriticRatingSource, c.CriticRatingFallback],
            FieldPriorities = FieldPriorityPolicy.Create(c.FieldPriorities.Select(e => new KeyValuePair<MetadataFieldKey, string>(e.Field, e.Sources))),
            UnifiedScore = new UnifiedScoreSettings
            {
                PriorMean = c.UnifiedScorePriorMean,
                Weights = new Dictionary<RatingSource, double>
                {
                    [RatingSource.Imdb] = c.UnifiedScoreImdbWeight,
                    [RatingSource.Tmdb] = c.UnifiedScoreTmdbWeight,
                    [RatingSource.Trakt] = c.UnifiedScoreTraktWeight,
                },
                MinimumVotes = new Dictionary<RatingSource, long>
                {
                    [RatingSource.Imdb] = c.UnifiedScoreImdbMinimumVotes,
                    [RatingSource.Tmdb] = c.UnifiedScoreTmdbMinimumVotes,
                    [RatingSource.Trakt] = c.UnifiedScoreTraktMinimumVotes,
                },
            },
        };
    }
}
