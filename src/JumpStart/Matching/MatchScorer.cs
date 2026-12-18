using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JumpStart.Core.Models;

namespace JumpStart.Matching;

/// <summary>
/// Scores search candidates with the signal table in docs/ARCHITECTURE.md §5.
/// The episode check (by season and episode, or by air date for an episode named by date) and the runtime are
/// applied when the caller checked them for the candidate.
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

    /// <summary>Points when the candidate series has the season and episode of the file, or an episode on its air date.</summary>
    public const int EpisodeFound = 10;

    /// <summary>Penalty when the candidate series does not have the season and episode of the file, or no single episode on its air date.</summary>
    public const int EpisodeMissing = -25;

    /// <summary>Points when the file's length is within 5% of the candidate's runtime.</summary>
    public const int RuntimeClose = 10;

    /// <summary>Points when the file's length is within 15% of the candidate's runtime.</summary>
    public const int RuntimeNear = 5;

    /// <summary>Penalty when the file's length is more than 30% away from the candidate's runtime.</summary>
    public const int RuntimeFar = -10;

    /// <summary>Penalty when the two best candidates are closer than <see cref="AmbiguityGap"/>.</summary>
    public const int AmbiguityPenalty = -15;

    /// <summary>Minimum lead the best candidate needs over the second to count as unambiguous.</summary>
    public const int AmbiguityGap = 10;

    /// <summary>
    /// Scores one candidate.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="candidate">The candidate, already of the searched kind.</param>
    /// <param name="checks">What was checked about the candidate beyond its search result, if anything.</param>
    /// <returns>The raw score (not clamped) and the contributing signals.</returns>
    public static (int Score, List<string> Signals) Score(MediaQuery query, MatchCandidate candidate, CandidateChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        var signals = new List<string>();
        var similarity = Math.Max(
            TitleSimilarity.Compare(query.Title, candidate.Title),
            TitleSimilarity.Compare(query.Title, candidate.OriginalTitle));
        var alternative = (checks?.AlternativeTitles ?? [])
            .Select(title => TitleSimilarity.Compare(query.Title, title))
            .DefaultIfEmpty(0)
            .Max();
        var byAlternative = alternative > similarity;
        similarity = Math.Max(similarity, alternative);
        var titlePoints = (int)Math.Round(TitleWeight * similarity, MidpointRounding.AwayFromZero);
        var score = titlePoints;
        signals.Add(string.Create(CultureInfo.InvariantCulture, $"{(byAlternative ? "alternative title" : "title")} similarity {similarity:0.00} +{titlePoints}"));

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

        if (checks?.EpisodeFound is bool found)
        {
            var points = found ? EpisodeFound : EpisodeMissing;
            score += points;
            var episode = query.SeasonNumber is null && query.EpisodeNumber is null && query.AirDate is DateOnly airDate
                ? string.Create(CultureInfo.InvariantCulture, $"aired {airDate:yyyy-MM-dd}")
                : string.Create(CultureInfo.InvariantCulture, $"S{query.SeasonNumber:00}E{query.EpisodeNumber:00}");
            signals.Add(string.Create(CultureInfo.InvariantCulture, $"episode {episode} {(found ? "exists" : "missing")} {points:+0;-0}"));
        }

        if (checks?.FileLength is TimeSpan length && length > TimeSpan.Zero && checks.RuntimeMinutes is int runtime && runtime > 0)
        {
            var difference = Math.Abs(length.TotalMinutes - runtime) / runtime;
            var points = difference switch
            {
                <= 0.05 => RuntimeClose,
                <= 0.15 => RuntimeNear,
                > 0.30 => RuntimeFar,
                _ => 0,
            };
            score += points;
            signals.Add(string.Create(CultureInfo.InvariantCulture, $"runtime {length.TotalMinutes:0} min vs {runtime} min {points:+0;-0;+0}"));
        }

        return (score, signals);
    }
}
