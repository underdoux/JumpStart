using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JumpStart.Core.Models;

namespace JumpStart.Matching;

/// <summary>
/// Ranks search candidates and decides whether the best one is a confident match.
/// </summary>
internal static class MediaIdentificationEngine
{
    /// <summary>Confidence of an identity confirmed by the provider from an external ID.</summary>
    public const int VerifiedIdConfidence = 100;

    /// <summary>
    /// Scores and ranks candidates. When the runner-up is within <see cref="MatchScorer.AmbiguityGap"/> of the leader,
    /// every candidate in that close group gets the ambiguity penalty, so none of them can pass as confident.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="candidates">Candidates in the provider's relevance order.</param>
    /// <param name="episodeChecks">For a series looked up for an episode file: whether each checked candidate
    /// (by provider item ID) has the file's episode. Candidates that were not checked get no episode signal.</param>
    /// <returns>Scored candidates ordered by raw score, best first; ties keep the provider's order.</returns>
    public static IReadOnlyList<ScoredCandidate> Rank(
        MediaQuery query,
        IReadOnlyList<MatchCandidate> candidates,
        IReadOnlyDictionary<string, bool>? episodeChecks = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);

        var scored = candidates
            .Select((candidate, index) => (candidate, index, result: MatchScorer.Score(query, candidate, EpisodeCheck(episodeChecks, candidate))))
            .OrderByDescending(x => x.result.Score)
            .ThenBy(x => x.index)
            .ToList();

        var ambiguous = scored.Count > 1 && scored[0].result.Score - scored[1].result.Score < MatchScorer.AmbiguityGap;
        var ranked = new List<ScoredCandidate>(scored.Count);
        foreach (var (candidate, _, (score, signals)) in scored)
        {
            var final = score;
            if (ambiguous && scored[0].result.Score - score < MatchScorer.AmbiguityGap)
            {
                final += MatchScorer.AmbiguityPenalty;
                signals.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"ambiguous: another candidate within {MatchScorer.AmbiguityGap} {MatchScorer.AmbiguityPenalty}"));
            }

            ranked.Add(new ScoredCandidate(candidate, new ConfidenceScore(final), signals));
        }

        return ranked;
    }

    private static bool? EpisodeCheck(IReadOnlyDictionary<string, bool>? checks, MatchCandidate candidate)
        => checks is not null && checks.TryGetValue(candidate.ProviderItemId, out var found) ? found : null;
}
