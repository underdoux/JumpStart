using System.Collections.Generic;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using Xunit;

namespace JumpStart.Tests.Aggregation;

public class FieldPriorityPolicyTests
{
    [Fact]
    public void Default_FollowsTheDocumentedTable()
    {
        var policy = FieldPriorityPolicy.Default;

        Assert.Equal([MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb], policy.For(MetadataFieldKey.Overview, MediaKind.Movie));
        Assert.Equal([MetadataSource.Tmdb, MetadataSource.Omdb], policy.For(MetadataFieldKey.OfficialRating, MediaKind.Movie));
        Assert.Equal([MetadataSource.Tvdb, MetadataSource.Tmdb, MetadataSource.Omdb], policy.For(MetadataFieldKey.Title, MediaKind.Episode));
        Assert.Equal([MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb], policy.For(MetadataFieldKey.Title, MediaKind.Series));
    }

    [Fact]
    public void Create_OverrideReplacesTheOrder()
    {
        var policy = FieldPriorityPolicy.Create([Entry(MetadataFieldKey.Overview, " omdb , Tmdb ")]);

        Assert.Equal([MetadataSource.Omdb, MetadataSource.Tmdb], policy.For(MetadataFieldKey.Overview, MediaKind.Movie));
        Assert.Equal([MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb], policy.For(MetadataFieldKey.Tagline, MediaKind.Movie));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Imdb, Nothing")]
    [InlineData("1, 2")]
    public void Create_InvalidOverride_KeepsTheDefault(string sources)
    {
        var policy = FieldPriorityPolicy.Create([Entry(MetadataFieldKey.Overview, sources)]);

        Assert.Equal(FieldPriorityPolicy.Default.For(MetadataFieldKey.Overview, MediaKind.Movie), policy.For(MetadataFieldKey.Overview, MediaKind.Movie));
    }

    [Fact]
    public void Create_DropsUnknownNamesAndDuplicates()
    {
        var policy = FieldPriorityPolicy.Create([Entry(MetadataFieldKey.Genres, "Nope, Omdb, omdb, Tmdb")]);

        Assert.Equal([MetadataSource.Omdb, MetadataSource.Tmdb], policy.For(MetadataFieldKey.Genres, MediaKind.Movie));
    }

    private static KeyValuePair<MetadataFieldKey, string> Entry(MetadataFieldKey field, string sources) => new(field, sources);
}
