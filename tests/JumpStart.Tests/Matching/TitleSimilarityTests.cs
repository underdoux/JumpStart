using JumpStart.Matching;
using Xunit;

namespace JumpStart.Tests.Matching;

public class TitleSimilarityTests
{
    [Theory]
    [InlineData("Amélie", "Amelie")]
    [InlineData("Mission: Impossible", "mission impossible")]
    [InlineData("Fast & Furious", "Fast and Furious")]
    [InlineData("Don't Look Up", "Dont Look Up")]
    [InlineData("  The   Matrix ", "the matrix")]
    public void Compare_EqualAfterFolding_IsOne(string a, string b)
    {
        Assert.Equal(1.0, TitleSimilarity.Compare(a, b));
    }

    [Fact]
    public void Compare_NearMiss_IsBelowOne()
    {
        var score = TitleSimilarity.Compare("The Matrix", "The Matrix Reloaded");
        Assert.InRange(score, 0.5, 0.99);
    }

    [Fact]
    public void Compare_Typo_StillScoresHigh()
    {
        Assert.True(TitleSimilarity.Compare("Interstellar", "Intersteller") > 0.75);
    }

    [Theory]
    [InlineData(null, "Dune")]
    [InlineData("", "Dune")]
    [InlineData("!!!", "Dune")]
    public void Compare_Empty_IsZero(string? a, string b)
    {
        Assert.Equal(0, TitleSimilarity.Compare(a, b));
    }

    [Fact]
    public void Normalize_FoldsDiacriticsPunctuationAndCase()
    {
        Assert.Equal("AMELIE LE FABULEUX DESTIN", TitleNormalizer.Normalize("Amélie: Le Fabuleux Destin!"));
    }
}
