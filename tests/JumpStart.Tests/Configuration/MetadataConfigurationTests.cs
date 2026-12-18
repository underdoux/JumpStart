using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using Xunit;

namespace JumpStart.Tests.Configuration;

public class MetadataConfigurationTests
{
    [Fact]
    public void Defaults_MatchTheDocumentation()
    {
        var config = new PluginConfiguration();

        Assert.True(config.EnableTmdb);
        Assert.True(config.EnableOmdb);
        Assert.True(config.EnableTrakt);
        Assert.True(config.EnableFanartTv);
        Assert.True(config.EnableTvdb);
        Assert.False(config.EnableAniList);
        Assert.False(config.EnableImdbDataset);
        Assert.Equal(80, config.MetadataMinimumConfidence);
        Assert.Equal((RatingChoice.Imdb, RatingChoice.Tmdb), (config.CommunityRatingSource, config.CommunityRatingFallback));
        Assert.Equal((RatingChoice.RottenTomatoes, RatingChoice.Metacritic), (config.CriticRatingSource, config.CriticRatingFallback));
        Assert.Equal((0.40, 0.35, 0.25), (config.UnifiedScoreImdbWeight, config.UnifiedScoreTmdbWeight, config.UnifiedScoreTraktWeight));
        Assert.Equal((1000, 100, 100), (config.UnifiedScoreImdbMinimumVotes, config.UnifiedScoreTmdbMinimumVotes, config.UnifiedScoreTraktMinimumVotes));
        Assert.Equal(6.5, config.UnifiedScorePriorMean);
        Assert.Equal(200, config.CacheSizeLimitMegabytes);
        Assert.Empty(config.FieldPriorities);
    }

    [Fact]
    public void Normalize_ClampsMetadataSettings()
    {
        var config = new PluginConfiguration
        {
            MetadataMinimumConfidence = 5,
            UnifiedScoreImdbWeight = double.NaN,
            UnifiedScoreTmdbWeight = 3,
            UnifiedScorePriorMean = -1,
            UnifiedScoreImdbMinimumVotes = -10,
            MaxCastMembers = 1000,
            CacheSizeLimitMegabytes = 1,
        };

        var changes = config.Normalize();

        Assert.Equal(7, changes.Count);
        Assert.Equal(60, config.MetadataMinimumConfidence);
        Assert.Equal(0, config.UnifiedScoreImdbWeight);
        Assert.Equal(1, config.UnifiedScoreTmdbWeight);
        Assert.Equal(0, config.UnifiedScorePriorMean);
        Assert.Equal(0, config.UnifiedScoreImdbMinimumVotes);
        Assert.Equal(200, config.MaxCastMembers);
        Assert.Equal(10, config.CacheSizeLimitMegabytes);
    }

    [Fact]
    public void Normalize_RatingChoiceInTheWrongField_IsReset()
    {
        var config = new PluginConfiguration
        {
            CommunityRatingSource = RatingChoice.RottenTomatoes,
            CriticRatingSource = RatingChoice.Imdb,
            CriticRatingFallback = (RatingChoice)99,
        };

        Assert.Equal(3, config.Normalize().Count);
        Assert.Equal(RatingChoice.Imdb, config.CommunityRatingSource);
        Assert.Equal(RatingChoice.RottenTomatoes, config.CriticRatingSource);
        Assert.Equal(RatingChoice.Metacritic, config.CriticRatingFallback);
    }

    [Fact]
    public void Normalize_DropsInvalidFieldPriorities()
    {
        var config = new PluginConfiguration
        {
            FieldPriorities =
            [
                new FieldPriorityEntry { Field = MetadataFieldKey.Overview, Sources = "Omdb, Tmdb" },
                new FieldPriorityEntry { Field = (MetadataFieldKey)999, Sources = "Tmdb" },
                new FieldPriorityEntry { Field = MetadataFieldKey.Title, Sources = " " },
                null!,
            ],
        };

        config.Normalize();

        Assert.Equal(MetadataFieldKey.Overview, Assert.Single(config.FieldPriorities).Field);
    }

    [Fact]
    public void Settings_AreBuiltFromConfiguration()
    {
        var config = new PluginConfiguration
        {
            MetadataMinimumConfidence = 90,
            CommunityRatingSource = RatingChoice.Unified,
            UnifiedScoreTraktWeight = 0,
            FieldPriorities = [new FieldPriorityEntry { Field = MetadataFieldKey.Overview, Sources = "Omdb" }],
        };

        var settings = EnrichmentSettingsSource.From(config);

        Assert.Equal(90, settings.MinimumConfidence);
        Assert.Equal([RatingChoice.Unified, RatingChoice.Tmdb], settings.CommunityRating);
        Assert.Equal(0, settings.UnifiedScore.Weights[RatingSource.Trakt]);
        Assert.Equal([MetadataSource.Omdb], settings.FieldPriorities.For(MetadataFieldKey.Overview, MediaKind.Movie));
    }

    [Fact]
    public void FieldPriorities_RoundTripThroughXmlSerializer()
    {
        var original = new PluginConfiguration
        {
            CommunityRatingSource = RatingChoice.Unified,
            UnifiedScoreImdbWeight = 0.5,
            FieldPriorities = [new FieldPriorityEntry { Field = MetadataFieldKey.Overview, Sources = "Omdb, Tmdb" }],
        };
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, original);

        using var reader = XmlReader.Create(new StringReader(buffer.ToString()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var copy = (PluginConfiguration)serializer.Deserialize(reader)!;

        Assert.Equal(RatingChoice.Unified, copy.CommunityRatingSource);
        Assert.Equal(0.5, copy.UnifiedScoreImdbWeight);
        Assert.Equal("Omdb, Tmdb", copy.FieldPriorities.Single().Sources);
    }
}
