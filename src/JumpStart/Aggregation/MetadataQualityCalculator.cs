using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Aggregation;

/// <summary>
/// Scores how complete an item's metadata is, as described in docs/PROVIDER_ANALYSIS.md §8.
/// </summary>
public static class MetadataQualityCalculator
{
    private static readonly IReadOnlyList<(QualityCheck Check, int Weight)> _titleWeights =
    [
        (QualityCheck.Title, 10),
        (QualityCheck.Overview, 15),
        (QualityCheck.PrimaryImage, 15),
        (QualityCheck.ProviderId, 15),
        (QualityCheck.PremiereDate, 10),
        (QualityCheck.Genres, 10),
        (QualityCheck.Backdrop, 10),
        (QualityCheck.CommunityRating, 5),
        (QualityCheck.Logo, 5),
        (QualityCheck.OfficialRating, 5),
    ];

    private static readonly IReadOnlyList<(QualityCheck Check, int Weight)> _episodeWeights =
    [
        (QualityCheck.Overview, 25),
        (QualityCheck.Title, 20),
        (QualityCheck.PremiereDate, 20),
        (QualityCheck.PrimaryImage, 20),
        (QualityCheck.ProviderId, 15),
    ];

    /// <summary>
    /// Gets the checks that count for a kind of item, with their weights, the most important first.
    /// Movies and series use the same checks; episodes use fewer; seasons are not scored.
    /// </summary>
    /// <param name="kind">The item kind.</param>
    /// <returns>The weighted checks; empty for a season.</returns>
    public static IReadOnlyList<(QualityCheck Check, int Weight)> WeightsFor(MediaKind kind) => kind switch
    {
        MediaKind.Movie or MediaKind.Series => _titleWeights,
        MediaKind.Episode => _episodeWeights,
        _ => [],
    };

    /// <summary>
    /// Scores an item from the checks it passes.
    /// </summary>
    /// <param name="kind">The item kind.</param>
    /// <param name="present">The checks the item passes. Checks that do not count for the kind are ignored.</param>
    /// <returns>The score and the failed checks, or <see langword="null"/> for a kind that is not scored.</returns>
    public static MetadataQualityResult? Calculate(MediaKind kind, IReadOnlySet<QualityCheck> present)
    {
        ArgumentNullException.ThrowIfNull(present);

        var weights = WeightsFor(kind);
        if (weights.Count == 0)
        {
            return null;
        }

        var total = weights.Sum(w => w.Weight);
        var passed = weights.Where(w => present.Contains(w.Check)).Sum(w => w.Weight);
        var missing = weights.Where(w => !present.Contains(w.Check)).Select(w => w.Check).ToArray();
        var score = (int)Math.Round(100.0 * passed / total, MidpointRounding.AwayFromZero);
        return new MetadataQualityResult(score, missing);
    }
}
