using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using Xunit;

namespace JumpStart.Tests.Core;

public class ConfidenceScoreTests
{
    [Theory]
    [InlineData(100, ConfidenceLevel.Exact)]
    [InlineData(95, ConfidenceLevel.Exact)]
    [InlineData(94, ConfidenceLevel.High)]
    [InlineData(80, ConfidenceLevel.High)]
    [InlineData(79, ConfidenceLevel.Medium)]
    [InlineData(60, ConfidenceLevel.Medium)]
    [InlineData(59, ConfidenceLevel.ManualReviewRequired)]
    [InlineData(0, ConfidenceLevel.ManualReviewRequired)]
    public void Level_MatchesDocumentedBands(int value, ConfidenceLevel expected)
    {
        Assert.Equal(expected, new ConfidenceScore(value).Level);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(250, 100)]
    public void Value_IsClampedTo0To100(int raw, int expected)
    {
        Assert.Equal(expected, new ConfidenceScore(raw).Value);
    }

    [Theory]
    [InlineData(59, 0)]
    [InlineData(10, 0)]
    public void AllowsAutomaticAction_NeverForManualReviewBand_EvenWithZeroThreshold(int value, int threshold)
    {
        Assert.False(new ConfidenceScore(value).AllowsAutomaticAction(threshold));
    }

    [Theory]
    [InlineData(95, 95, true)]
    [InlineData(94, 95, false)]
    [InlineData(80, 80, true)]
    public void AllowsAutomaticAction_RespectsThreshold(int value, int threshold, bool expected)
    {
        Assert.Equal(expected, new ConfidenceScore(value).AllowsAutomaticAction(threshold));
    }
}
