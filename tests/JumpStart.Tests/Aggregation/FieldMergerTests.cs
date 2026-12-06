using System;
using System.Linq;
using JumpStart.Aggregation;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using Xunit;

namespace JumpStart.Tests.Aggregation;

public class FieldMergerTests
{
    private static readonly ProviderRecord _tmdb = new()
    {
        Source = MetadataSource.Tmdb,
        Kind = MediaKind.Movie,
        Language = "de",
        Ids = new ExternalIds { Tmdb = "603" },
        Title = "Matrix",
        Overview = null,
        PremiereDate = new DateOnly(1999, 3, 31),
        Genres = ["Action", "Science Fiction", "action"],
        People = [new PersonCredit("Keanu Reeves", PersonRole.Actor)],
    };

    private static readonly ProviderRecord _omdb = new()
    {
        Source = MetadataSource.Omdb,
        Kind = MediaKind.Movie,
        Language = "en",
        Ids = new ExternalIds { Imdb = "tt0133093" },
        Title = "The Matrix",
        Overview = "English plot.",
        OfficialRating = "R",
        PremiereDate = new DateOnly(1999, 3, 31),
        Genres = ["Sci-Fi"],
        RuntimeMinutes = 136,
    };

    [Fact]
    public void Merge_TakesEachFieldFromTheFirstProviderThatHasIt()
    {
        var merged = FieldMerger.Merge(_tmdb, [_tmdb, _omdb], FieldPriorityPolicy.Default, "de");

        Assert.Equal("Matrix", merged.Values.Title);
        Assert.Equal("English plot.", merged.Values.Overview); // TMDB had none
        Assert.Equal("R", merged.Values.OfficialRating);
        Assert.Equal(136, merged.Values.RuntimeMinutes);
        Assert.Equal(new ExternalIds { Tmdb = "603", Imdb = "tt0133093" }, merged.Values.Ids);
    }

    [Fact]
    public void Merge_RecordsProvenanceForEveryField()
    {
        var merged = FieldMerger.Merge(_tmdb, [_tmdb, _omdb], FieldPriorityPolicy.Default, "de");
        var provenance = merged.Provenance.ToDictionary(p => p.Field, p => p.Source);

        Assert.Equal(MetadataSource.Tmdb, provenance[MetadataFieldKey.Title]);
        Assert.Equal(MetadataSource.Omdb, provenance[MetadataFieldKey.Overview]);
        Assert.Equal(MetadataSource.Omdb, provenance[MetadataFieldKey.Runtime]);
        Assert.Equal(MetadataSource.Tmdb, provenance[MetadataFieldKey.Genres]);
        Assert.False(provenance.ContainsKey(MetadataFieldKey.Tagline));
        Assert.All(merged.Provenance, p => Assert.Equal(64, p.ValueHash.Length));
    }

    [Fact]
    public void Merge_ListsComeFromOneProvider_DeduplicatedCaseInsensitively()
    {
        var merged = FieldMerger.Merge(_tmdb, [_tmdb, _omdb], FieldPriorityPolicy.Default, "de");

        Assert.Equal(["Action", "Science Fiction"], merged.Values.Genres);
    }

    [Fact]
    public void Merge_PrefersTextInTheRequestedLanguage()
    {
        var english = _tmdb with { Language = "en", Overview = "TMDB English overview" };
        var german = _omdb with { Language = "de", Overview = "Deutsche Handlung" };

        var merged = FieldMerger.Merge(english, [english, german], FieldPriorityPolicy.Default, "de");

        Assert.Equal("Deutsche Handlung", merged.Values.Overview);
    }

    [Fact]
    public void Merge_RejectsDatesFarFromTheIdentifiedYear()
    {
        var tmdb = _tmdb with { PremiereDate = null };
        var identity = tmdb with { PremiereDate = new DateOnly(1999, 1, 1) };
        var wrong = _omdb with { PremiereDate = new DateOnly(2003, 5, 15) };
        var policy = FieldPriorityPolicy.Create([new(MetadataFieldKey.PremiereDate, "Omdb, Tmdb")]);

        var merged = FieldMerger.Merge(identity, [identity, wrong], policy, "en");

        Assert.Equal(new DateOnly(1999, 1, 1), merged.Values.PremiereDate);
    }

    [Fact]
    public void Merge_RespectsUserOverrides()
    {
        var policy = FieldPriorityPolicy.Create([new(MetadataFieldKey.Title, "Omdb, Tmdb")]);

        var merged = FieldMerger.Merge(_tmdb, [_tmdb, _omdb], policy, "en");

        Assert.Equal("The Matrix", merged.Values.Title);
    }

    [Fact]
    public void Merge_ProviderNotInPolicy_IsNeverUsedForThatField()
    {
        var merged = FieldMerger.Merge(_tmdb, [_tmdb, _omdb with { Studios = ["Somebody"] }], FieldPriorityPolicy.Default, "de");

        Assert.Empty(merged.Values.Studios); // studios come from TMDB/TVDB only
    }
}
