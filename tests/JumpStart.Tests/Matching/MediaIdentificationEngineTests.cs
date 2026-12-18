using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Matching;
using Xunit;

namespace JumpStart.Tests.Matching;

public class MediaIdentificationEngineTests
{
    private static readonly MatchCandidate[] _dune =
    [
        new(MetadataSource.Tmdb, "438631", "Dune") { Year = 2021 },
        new(MetadataSource.Tmdb, "841", "Dune") { Year = 1984 },
        new(MetadataSource.Tmdb, "693134", "Dune: Part Two") { Year = 2024 },
    ];

    [Fact]
    public void Rank_ExactTitleAndYear_IsHighConfidence()
    {
        var ranked = MediaIdentificationEngine.Rank(Query("Dune", 2021), _dune);

        Assert.Equal("438631", ranked[0].Candidate.ProviderItemId);
        Assert.Equal(80, ranked[0].Confidence.Value); // 45 title + 25 year + 10 kind
        Assert.Equal(ConfidenceLevel.High, ranked[0].Confidence.Level);
    }

    [Fact]
    public void Rank_SameTitleRemake_YearPicksTheRightOne()
    {
        var ranked = MediaIdentificationEngine.Rank(Query("Dune", 1984), _dune);

        Assert.Equal("841", ranked[0].Candidate.ProviderItemId);
        Assert.Equal(80, ranked[0].Confidence.Value);
        Assert.Equal(25, ranked[1].Confidence.Value); // 45 - 30 + 10
    }

    [Fact]
    public void Rank_SameTitleWithoutYear_IsAmbiguousAndNeedsReview()
    {
        var ranked = MediaIdentificationEngine.Rank(Query("Dune", null), _dune);

        // Both "Dune" entries score 55 and get the ambiguity penalty; neither may pass as confident.
        Assert.Equal(40, ranked[0].Confidence.Value);
        Assert.Equal(40, ranked[1].Confidence.Value);
        Assert.Equal(ConfidenceLevel.ManualReviewRequired, ranked[0].Confidence.Level);
        Assert.Contains(ranked[0].Signals, s => s.StartsWith("ambiguous", System.StringComparison.Ordinal));
        Assert.Equal("438631", ranked[0].Candidate.ProviderItemId); // ties keep the provider's order
    }

    [Fact]
    public void Rank_EpisodeCheck_SettlesTwoSeriesWithTheSameTitle()
    {
        MatchCandidate[] office = [new(MetadataSource.Tmdb, "2996", "The Office"), new(MetadataSource.Tmdb, "2316", "The Office")];
        var query = new MediaQuery { Kind = MediaKind.Series, Title = "The Office", SeasonNumber = 5, EpisodeNumber = 1 };

        var alone = MediaIdentificationEngine.Rank(query, office);
        var ranked = MediaIdentificationEngine.Rank(query, office, new Dictionary<string, CandidateChecks> { ["2996"] = new() { EpisodeFound = false }, ["2316"] = new() { EpisodeFound = true } });

        Assert.Equal(40, alone[0].Confidence.Value); // 55 - 15: ambiguous
        Assert.Equal("2316", ranked[0].Candidate.ProviderItemId);
        Assert.Equal(65, ranked[0].Confidence.Value); // 45 title + 10 kind + 10 episode, no longer ambiguous
        Assert.Equal(30, ranked[1].Confidence.Value); // 45 + 10 - 25
        Assert.Contains("episode S05E01 exists +10", ranked[0].Signals);
        Assert.Contains("episode S05E01 missing -25", ranked[1].Signals);
    }

    [Fact]
    public void Rank_AlternativeTitle_OnlyEverRaisesTheTitleScore()
    {
        var query = new MediaQuery { Kind = MediaKind.Movie, Title = "Sen to Chihiro no Kamikakushi", Year = 2001 };
        var candidate = new MatchCandidate(MetadataSource.Tmdb, "129", "Spirited Away") { Year = 2001 };
        var matrix = new MediaQuery { Kind = MediaKind.Movie, Title = "The Matrix", Year = 1999 };
        var matrixCandidate = new MatchCandidate(MetadataSource.Tmdb, "603", "The Matrix") { Year = 1999 };

        var ranked = MediaIdentificationEngine.Rank(query, [candidate], new Dictionary<string, CandidateChecks> { ["129"] = new() { AlternativeTitles = ["Sen to Chihiro no Kamikakushi"] } });
        var unchanged = MediaIdentificationEngine.Rank(matrix, [matrixCandidate], new Dictionary<string, CandidateChecks> { ["603"] = new() { AlternativeTitles = ["Matriks"] } });

        Assert.Equal(80, ranked[0].Confidence.Value);
        Assert.Contains("alternative title similarity 1.00 +45", ranked[0].Signals);
        Assert.Equal(80, unchanged[0].Confidence.Value);
        Assert.Contains("title similarity 1.00 +45", unchanged[0].Signals);
    }

    [Fact]
    public void Rank_CandidatesThatWereNotChecked_GetNoEpisodeSignal()
    {
        var query = new MediaQuery { Kind = MediaKind.Series, Title = "Dune", Year = 2021, SeasonNumber = 1, EpisodeNumber = 1 };

        var ranked = MediaIdentificationEngine.Rank(query, _dune, new Dictionary<string, CandidateChecks> { ["438631"] = new() { EpisodeFound = true } });

        Assert.Equal(90, ranked[0].Confidence.Value);
        Assert.DoesNotContain(ranked[1].Signals, s => s.StartsWith("episode", System.StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(136, 136, 10)] // same length
    [InlineData(142, 136, 10)] // 4%
    [InlineData(150, 136, 5)] // 10%
    [InlineData(165, 136, 0)] // 21%
    [InlineData(190, 136, -10)] // 40%
    public void Rank_FileLength_ComparedWithTheRuntime(int fileMinutes, int runtime, int points)
    {
        var checks = new Dictionary<string, CandidateChecks> { ["438631"] = new() { FileLength = TimeSpan.FromMinutes(fileMinutes), RuntimeMinutes = runtime } };

        var ranked = MediaIdentificationEngine.Rank(Query("Dune", 2021), _dune, checks);

        Assert.Equal(80 + points, ranked[0].Confidence.Value);
        Assert.Contains(ranked[0].Signals, s => s.StartsWith(FormattableString.Invariant($"runtime {fileMinutes} min vs {runtime} min"), StringComparison.Ordinal));
    }

    [Fact]
    public void Rank_UnknownRuntime_GivesNoRuntimeSignal()
    {
        var checks = new Dictionary<string, CandidateChecks> { ["438631"] = new() { FileLength = TimeSpan.FromMinutes(155) } };

        var ranked = MediaIdentificationEngine.Rank(Query("Dune", 2021), _dune, checks);

        Assert.Equal(80, ranked[0].Confidence.Value);
        Assert.DoesNotContain(ranked[0].Signals, s => s.StartsWith("runtime", StringComparison.Ordinal));
    }

    [Fact]
    public void Rank_YearOffByOne_IsMediumConfidence()
    {
        var ranked = MediaIdentificationEngine.Rank(Query("Dune", 2022), _dune);

        Assert.Equal(67, ranked[0].Confidence.Value); // 45 + 12 + 10
        Assert.Equal(ConfidenceLevel.Medium, ranked[0].Confidence.Level);
    }

    [Fact]
    public void Rank_OriginalTitleCounts()
    {
        MatchCandidate[] candidates = [new(MetadataSource.Tmdb, "194", "Amélie") { OriginalTitle = "Le Fabuleux Destin d'Amélie Poulain", Year = 2001 }];

        var ranked = MediaIdentificationEngine.Rank(Query("Le Fabuleux Destin d'Amelie Poulain", 2001), candidates);

        Assert.Equal(80, ranked[0].Confidence.Value);
    }

    [Fact]
    public void Rank_NoCandidates_IsEmpty()
    {
        Assert.Empty(MediaIdentificationEngine.Rank(Query("Nothing", 2000), []));
    }

    [Fact]
    public void Rank_SignalsExplainTheScore()
    {
        var signals = MediaIdentificationEngine.Rank(Query("Dune", 2021), _dune)[0].Signals;

        Assert.Equal(["title similarity 1.00 +45", "year 2021 vs 2021 +25", "kind Movie +10"], signals.ToArray());
    }

    private static MediaQuery Query(string title, int? year) => new() { Kind = MediaKind.Movie, Title = title, Year = year };
}
