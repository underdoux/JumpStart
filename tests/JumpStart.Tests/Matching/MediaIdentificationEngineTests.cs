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
