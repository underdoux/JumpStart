using System;
using System.Collections.Generic;
using System.Globalization;
using JumpStart.Core.Models;

namespace JumpStart.Matching;

/// <summary>
/// Scores search candidates with the signal table in docs/ARCHITECTURE.md §5.
/// Signals that need data this phase does not have yet (runtime probe, episode check, air date) are not applied.
/// </summary>
internal static class MatchScorer
{
    /// <summary>Maximum points for title similarity.</summary>
    public const int TitleWeight = 45;

    /// <summary>Points for an exact year.</summary>
    public const int YearExact = 25;

    /// <summary>Points for a year one off (release dates differ by country).</summary>
    public const int YearNear = 12;

    /// <summary>Penalty for a year more than one off.</summary>
    public const int YearMismatch = -30;

    /// <summary>Points when the candidate is the kind that was searched for.</summary>
    public const int KindAgreement = 10;

    /// <summary>Penalty when the two best candidates are closer than <see cref="AmbiguityGap"/>.</summary>
    public const int AmbiguityPenalty = -15;

    /// <summary>Minimum lead the best candidate needs over the second to count as unambiguous.</summary>
    public const int AmbiguityGap = 10;

    /// <summary>
    /// Scores one candidate.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="candidate">The candidate, already of the searched kind.</param>
    /// <returns>The raw score (not clamped) and the contributing signals.</returns>
    public static (int Score, List<string> Signals) Score(MediaQuery query, MatchCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        var signals = new List<string>();
        var similarity = Math.Max(
            TitleSimilarity.Compare(query.Title, candidate.Title),
            TitleSimilarity.Compare(query.Title, candidate.OriginalTitle));
        var titlePoints = (int)Math.Round(TitleWeight * similarity, MidpointRounding.AwayFromZero);
        var score = titlePoints;
        signals.Add(string.Create(CultureInfo.InvariantCulture, $"title similarity {similarity:0.00} +{titlePoints}"));

        if (query.Year is int wanted && candidate.Year is int actual)
        {
            var difference = Math.Abs(wanted - actual);
            var points = difference switch
            {
                0 => YearExact,
                1 => YearNear,
                _ => YearMismatch,
            };
            score += points;
            signals.Add(string.Create(CultureInfo.InvariantCulture, $"year {actual} vs {wanted} {points:+0;-0}"));
        }
        else
        {
            signals.Add("year unknown +0");
        }

        score += KindAgreement;
        signals.Add(string.Create(CultureInfo.InvariantCulture, $"kind {query.Kind} +{KindAgreement}"));

        return (score, signals);
    }
}
