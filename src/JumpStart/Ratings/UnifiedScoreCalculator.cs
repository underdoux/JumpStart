using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Models;

namespace JumpStart.Ratings;

/// <summary>
/// Computes the Unified Score described in docs/PROVIDER_ANALYSIS.md §5.
/// </summary>
public static class UnifiedScoreCalculator
{
    /// <summary>
    /// Combines ratings into one 0–10 score.
    /// Missing ratings are left out and the remaining weights renormalized; they never count as zero.
    /// </summary>
    /// <param name="ratings">Available ratings; at most one per source is used (the first).</param>
    /// <param name="settings">Weights and Bayesian parameters.</param>
    /// <returns>The score with its inputs.</returns>
    public static UnifiedScoreResult Calculate(IEnumerable<ProviderRating> ratings, UnifiedScoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        ArgumentNullException.ThrowIfNull(settings);

        var totalWeight = settings.Weights.Values.Where(w => w > 0).Sum();
        var inputs = new List<UnifiedScoreInput>();

        foreach (var rating in ratings.Where(r => r.IsValid()).DistinctBy(r => r.Source))
        {
            if (!settings.Weights.TryGetValue(rating.Source, out var weight) || weight <= 0)
            {
                continue;
            }

            var normalized = rating.Normalized;
            var adjusted = normalized;
            if (rating.Votes is long votes && settings.MinimumVotes.TryGetValue(rating.Source, out var m) && m > 0)
            {
                adjusted = ((double)votes / (votes + m) * normalized) + ((double)m / (votes + m) * settings.PriorMean);
            }

            inputs.Add(new UnifiedScoreInput(rating.Source, rating.Score, rating.MaxScore, normalized, rating.Votes, adjusted, weight));
        }

        var availableWeight = inputs.Sum(i => i.Weight);
        var share = totalWeight > 0 ? availableWeight / totalWeight : 0;
        if (inputs.Count == 0 || share < settings.MinimumWeightShare)
        {
            return new UnifiedScoreResult(null, inputs, share);
        }

        var value = inputs.Sum(i => i.Weight * i.Adjusted) / availableWeight;
        return new UnifiedScoreResult(Math.Round(value, 2, MidpointRounding.AwayFromZero), inputs, share);
    }
}
