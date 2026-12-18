using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using Xunit;

namespace JumpStart.Tests.Aggregation;

public class MetadataQualityCalculatorTests
{
    [Theory]
    [InlineData(MediaKind.Movie)]
    [InlineData(MediaKind.Series)]
    [InlineData(MediaKind.Episode)]
    public void Weights_AddUpToOneHundred(MediaKind kind)
    {
        Assert.Equal(100, MetadataQualityCalculator.WeightsFor(kind).Sum(w => w.Weight));
    }

    [Fact]
    public void Movie_WithEverything_ScoresOneHundred_WithNothingMissing()
    {
        var result = MetadataQualityCalculator.Calculate(MediaKind.Movie, Enum.GetValues<QualityCheck>().ToHashSet())!;

        Assert.Equal(100, result.Score);
        Assert.Empty(result.Missing);
    }

    [Fact]
    public void Movie_WithNothing_ScoresZero_AndListsTheMostImportantFirst()
    {
        var result = MetadataQualityCalculator.Calculate(MediaKind.Movie, new HashSet<QualityCheck>())!;

        Assert.Equal(0, result.Score);
        Assert.Equal(10, result.Missing.Count);
        Assert.Equal([QualityCheck.Title, QualityCheck.Overview, QualityCheck.PrimaryImage, QualityCheck.ProviderId], result.Missing.Take(4));
    }

    [Fact]
    public void Movie_MissingOverviewAndLogo_LosesTheirWeights()
    {
        var present = Enum.GetValues<QualityCheck>().Except([QualityCheck.Overview, QualityCheck.Logo]).ToHashSet();

        var result = MetadataQualityCalculator.Calculate(MediaKind.Movie, present)!;

        Assert.Equal(80, result.Score);
        Assert.Equal([QualityCheck.Overview, QualityCheck.Logo], result.Missing);
    }

    [Fact]
    public void Episode_IgnoresChecksThatOnlyCountForTitles()
    {
        var present = new HashSet<QualityCheck> { QualityCheck.Title, QualityCheck.Overview, QualityCheck.PremiereDate, QualityCheck.PrimaryImage, QualityCheck.ProviderId };

        var result = MetadataQualityCalculator.Calculate(MediaKind.Episode, present)!;

        Assert.Equal(100, result.Score);
        Assert.Empty(result.Missing);
    }

    [Fact]
    public void Episode_WithoutThumbnail_ScoresEighty()
    {
        var present = new HashSet<QualityCheck> { QualityCheck.Title, QualityCheck.Overview, QualityCheck.PremiereDate, QualityCheck.ProviderId, QualityCheck.Backdrop };

        var result = MetadataQualityCalculator.Calculate(MediaKind.Episode, present)!;

        Assert.Equal(80, result.Score);
        Assert.Equal([QualityCheck.PrimaryImage], result.Missing);
    }

    [Fact]
    public void Season_IsNotScored()
    {
        Assert.Null(MetadataQualityCalculator.Calculate(MediaKind.Season, new HashSet<QualityCheck>()));
        Assert.Empty(MetadataQualityCalculator.WeightsFor(MediaKind.Season));
    }
}
