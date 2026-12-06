using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Ratings;

/// <summary>
/// Chooses the values of Jellyfin's two native rating fields from the collected ratings.
/// </summary>
public static class RatingSelector
{
    /// <summary>
    /// Picks the community rating (0–10): the first choice that has a value.
    /// </summary>
    /// <param name="ratings">Collected ratings.</param>
    /// <param name="unified">The Unified Score.</param>
    /// <param name="choices">Preferred source, then fallbacks. Critic-only sources are ignored.</param>
    /// <returns>The value rounded to one decimal, or <c>null</c> to leave the field alone.</returns>
    public static float? SelectCommunityRating(IReadOnlyList<ProviderRating> ratings, UnifiedScoreResult? unified, params RatingChoice[] choices)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        ArgumentNullException.ThrowIfNull(choices);

        foreach (var choice in choices)
        {
            double? value = choice switch
            {
                RatingChoice.Unified => unified?.Value,
                RatingChoice.Imdb => Find(ratings, RatingSource.Imdb)?.Normalized,
                RatingChoice.Tmdb => Find(ratings, RatingSource.Tmdb)?.Normalized,
                RatingChoice.Trakt => Find(ratings, RatingSource.Trakt)?.Normalized,
                _ => null,
            };

            if (value is double v)
            {
                return (float)Math.Round(v, 1, MidpointRounding.AwayFromZero);
            }
        }

        return null;
    }

    /// <summary>
    /// Picks the critic rating (0–100): the first choice that has a value.
    /// </summary>
    /// <param name="ratings">Collected ratings.</param>
    /// <param name="choices">Preferred source, then fallbacks. Only Rotten Tomatoes and Metacritic are critic sources.</param>
    /// <returns>The value, or <c>null</c> to leave the field alone.</returns>
    public static float? SelectCriticRating(IReadOnlyList<ProviderRating> ratings, params RatingChoice[] choices)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        ArgumentNullException.ThrowIfNull(choices);

        foreach (var choice in choices)
        {
            var rating = choice switch
            {
                RatingChoice.RottenTomatoes => Find(ratings, RatingSource.RottenTomatoes),
                RatingChoice.Metacritic => Find(ratings, RatingSource.Metacritic),
                _ => null,
            };

            if (rating is not null)
            {
                return (float)Math.Round(rating.Normalized * 10, 0, MidpointRounding.AwayFromZero);
            }
        }

        return null;
    }

    private static ProviderRating? Find(IReadOnlyList<ProviderRating> ratings, RatingSource source)
        => ratings.FirstOrDefault(r => r.Source == source && r.IsValid());
}
