using System;
using System.Collections.Generic;
using System.Globalization;
using JumpStart.Core.Models;

namespace JumpStart.Matching;

/// <summary>
/// Scores search candidates with the signal table in docs/ARCHITECTURE.md §5.
/// The episode check is applied when the caller checked the candidate series for the episode of the file.
/// Runtime and air date are not applied yet.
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

    /// <summary>Points when the candidate series has the season and episode of the file.</summary>
    public const int EpisodeFound = 10;

    /// <summary>Penalty when the candidate series does not have the season and episode of the file.</summary>
    public const int EpisodeMissing = -25;

    /// <summary>Penalty when the two best candidates are closer than <see cref="AmbiguityGap"/>.</summary>
    public const int AmbiguityPenalty = -15;

    /// <summary>Minimum lead the best candidate needs over the second to count as unambiguous.</summary>
    public const int AmbiguityGap = 10;

    /// <summary>
    /// Scores one candidate.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="candidate">The candidate, already of the searched kind.</param>
    /// <param name="episodeFound">Whether the candidate series has the file's episode; <c>null</c> when not checked.</param>
    /// <returns>The raw score (not clamped) and the contributing signals.</returns>
    public static (int Score, List<string> Signals) Score(MediaQuery query, MatchCandidate candidate, bool? episodeFound = null)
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

        if (episodeFound is bool found)
        {
            var points = found ? EpisodeFound : EpisodeMissing;
            score += points;
            signals.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"episode S{query.SeasonNumber:00}E{query.EpisodeNumber:00} {(found ? "exists" : "missing")} {points:+0;-0}"));
        }

        return (score, signals);
    }
}
