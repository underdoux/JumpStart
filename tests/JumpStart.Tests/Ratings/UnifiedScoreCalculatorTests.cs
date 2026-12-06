using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Ratings;
using Xunit;

namespace JumpStart.Tests.Ratings;

public class UnifiedScoreCalculatorTests
{
    // Expected values computed by hand from docs/PROVIDER_ANALYSIS.md §5:
    // IMDb adj = (2,197,534 / 2,198,534) · 8.7 + (1,000 / 2,198,534) · 6.5 = 8.69900
    // TMDB adj = (26,000 / 26,100) · 8.2 + (100 / 26,100) · 6.5 = 8.19349
    // Unified = (0.40 · 8.69900 + 0.35 · 8.19349) / 0.75 = 8.46309 → 8.46
    [Fact]
    public void Calculate_MatchesTheDocumentedFormula()
    {
        var result = UnifiedScoreCalculator.Calculate([Imdb(8.7, 2_197_534), Tmdb(8.2, 26_000)], UnifiedScoreSettings.Default);

        Assert.Equal(8.46, result.Value);
        Assert.Equal(0.75, result.AvailableWeightShare, 6);
        Assert.Equal(8.69900, result.Inputs[0].Adjusted, 5);
        Assert.Equal(8.19349, result.Inputs[1].Adjusted, 5);
    }

    [Fact]
    public void Calculate_LowVoteRating_IsPulledTowardThePrior()
    {
        // TMDB 9.8 from 12 votes adjusts to 6.85; it cannot outrank a well-voted 8.5.
        var result = UnifiedScoreCalculator.Calculate([Imdb(8.5, 250_000), Tmdb(9.8, 12)], UnifiedScoreSettings.Default);

        Assert.Equal(6.85357, result.Inputs[1].Adjusted, 5);
        Assert.Equal(7.73, result.Value);
    }

    [Fact]
    public void Calculate_MissingRatings_AreExcludedNotZero()
    {
        var withOne = UnifiedScoreCalculator.Calculate([Imdb(8.0, 1_000_000_000)], UnifiedScoreSettings.Default with { MinimumWeightShare = 0 });

        // Only IMDb: its own adjusted score, not dragged down by absent TMDB and Trakt.
        Assert.Equal(8.0, withOne.Value);
    }

    [Fact]
    public void Calculate_TooLittleWeight_IsInsufficientData()
    {
        var result = UnifiedScoreCalculator.Calculate([Trakt(7.5, 5000)], UnifiedScoreSettings.Default);

        Assert.True(result.InsufficientData);
        Assert.Null(result.Value);
        Assert.Single(result.Inputs);
    }

    [Fact]
    public void Calculate_NoRatings_IsInsufficientData()
    {
        Assert.True(UnifiedScoreCalculator.Calculate([], UnifiedScoreSettings.Default).InsufficientData);
    }

    [Fact]
    public void Calculate_IgnoresInvalidAndUnweightedRatings()
    {
        var invalid = new ProviderRating(RatingSource.Tmdb, MetadataSource.Tmdb, 11, 10) { Votes = 100 };
        var critic = new ProviderRating(RatingSource.RottenTomatoes, MetadataSource.Omdb, 90, 100);

        var result = UnifiedScoreCalculator.Calculate([invalid, critic, Imdb(7.0, 10_000)], UnifiedScoreSettings.Default);

        Assert.Single(result.Inputs);
        Assert.Equal(RatingSource.Imdb, result.Inputs[0].Source);
    }

    [Fact]
    public void Calculate_UsesFirstRatingPerSource()
    {
        var result = UnifiedScoreCalculator.Calculate([Imdb(7.0, 10_000_000), Imdb(2.0, 10_000_000), Tmdb(7.0, 10_000_000)], UnifiedScoreSettings.Default);

        Assert.Equal(7.0, result.Value);
    }

    private static ProviderRating Imdb(double score, long votes) => new(RatingSource.Imdb, MetadataSource.Omdb, score, 10) { Votes = votes };

    private static ProviderRating Tmdb(double score, long votes) => new(RatingSource.Tmdb, MetadataSource.Tmdb, score, 10) { Votes = votes };

    private static ProviderRating Trakt(double score, long votes) => new(RatingSource.Trakt, MetadataSource.Trakt, score, 10) { Votes = votes };
}
