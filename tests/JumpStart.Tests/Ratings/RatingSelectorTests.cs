using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Ratings;
using Xunit;

namespace JumpStart.Tests.Ratings;

public class RatingSelectorTests
{
    private static readonly ProviderRating[] _ratings =
    [
        new(RatingSource.Tmdb, MetadataSource.Tmdb, 8.24, 10) { Votes = 1000 },
        new(RatingSource.RottenTomatoes, MetadataSource.Omdb, 83, 100),
        new(RatingSource.Metacritic, MetadataSource.Omdb, 73, 100),
    ];

    [Fact]
    public void Community_PreferredMissing_UsesFallback()
    {
        Assert.Equal(8.2f, RatingSelector.SelectCommunityRating(_ratings, null, RatingChoice.Imdb, RatingChoice.Tmdb));
    }

    [Fact]
    public void Community_NothingAvailable_IsNull()
    {
        Assert.Null(RatingSelector.SelectCommunityRating(_ratings, null, RatingChoice.Imdb, RatingChoice.Trakt));
        Assert.Null(RatingSelector.SelectCommunityRating(_ratings, null, RatingChoice.None));
    }

    [Fact]
    public void Community_CriticSourcesAreIgnored()
    {
        Assert.Null(RatingSelector.SelectCommunityRating(_ratings, null, RatingChoice.RottenTomatoes));
    }

    [Fact]
    public void Community_Unified_UsesTheScore()
    {
        var unified = new UnifiedScoreResult(7.46, [], 1);
        Assert.Equal(7.5f, RatingSelector.SelectCommunityRating(_ratings, unified, RatingChoice.Unified));
    }

    [Fact]
    public void Critic_IsOnAHundredPointScale()
    {
        Assert.Equal(83f, RatingSelector.SelectCriticRating(_ratings, RatingChoice.RottenTomatoes, RatingChoice.Metacritic));
        Assert.Equal(73f, RatingSelector.SelectCriticRating(_ratings, RatingChoice.Metacritic));
        Assert.Null(RatingSelector.SelectCriticRating(_ratings, RatingChoice.Imdb));
    }
}
