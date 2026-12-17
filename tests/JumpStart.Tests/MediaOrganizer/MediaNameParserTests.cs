using System;
using System.IO;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.MediaOrganizer.Classification;
using JumpStart.MediaOrganizer.Parsing;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer;

public sealed class MediaNameParserTests
{
    [Theory]
    [InlineData("The.Matrix.1999.1080p.BluRay.mkv", "The Matrix", 1999)]
    [InlineData("Dune.Part.Two.2024.2160p.WEB-DL.mkv", "Dune Part Two", 2024)]
    [InlineData("Film baru (2024).mp4", "Film baru", 2024)]
    public void MovieNamesKeepTitleAndReleaseYear(string filename, string expectedTitle, int expectedYear)
    {
        using var temp = new TempDirectory();
        var parsed = new MediaNameParser().Parse(Path.Combine(temp.Path, filename), temp.Path, OrganizerRootKind.Movies);

        Assert.Equal(expectedTitle, parsed.Title);
        Assert.Equal(expectedYear, parsed.Year);
        Assert.Equal(MediaClass.Movie, MediaClassifier.Classify(parsed, OrganizerRootKind.Movies).Class);
    }

    [Theory]
    [InlineData("The.Matrix.1999.1080p.mkv", "The Matrix", 1999)]
    [InlineData("The.Matrix.1999.mkv", "The Matrix", 1999)]
    [InlineData("Blade.Runner.2049.2017.2160p.mkv", "Blade Runner 2049", 2017)]
    public void InboxMovieYearIsNotReadAsSeasonAndEpisode(string filename, string expectedTitle, int expectedYear)
    {
        // Emby.Naming would read "1999" as S19E99; an inbox needs an explicit episode marker.
        using var temp = new TempDirectory();
        var parsed = new MediaNameParser().Parse(Path.Combine(temp.Path, filename), temp.Path, OrganizerRootKind.Inbox);

        Assert.Equal(expectedTitle, parsed.Title);
        Assert.Equal(expectedYear, parsed.Year);
        Assert.Null(parsed.SeasonNumber);
        Assert.Equal(MediaClass.Movie, MediaClassifier.Classify(parsed, OrganizerRootKind.Inbox).Class);
    }

    [Theory]
    [InlineData("Breaking.Bad.S01E02.mkv", 1, 2)]
    [InlineData("breaking_bad_s01e02.mkv", 1, 2)]
    [InlineData("Show 1x05.mkv", 1, 5)]
    public void InboxEpisodeWithExplicitMarkerIsAnEpisode(string filename, int season, int episode)
    {
        using var temp = new TempDirectory();
        var parsed = new MediaNameParser().Parse(Path.Combine(temp.Path, filename), temp.Path, OrganizerRootKind.Inbox);

        Assert.Equal(season, parsed.SeasonNumber);
        Assert.Equal(episode, parsed.EpisodeNumber);
        Assert.Equal(MediaClass.Episode, MediaClassifier.Classify(parsed, OrganizerRootKind.Inbox).Class);
    }

    [Fact]
    public void InboxBareNumberIsNotAnAbsoluteEpisode()
    {
        using var temp = new TempDirectory();
        var parsed = new MediaNameParser().Parse(Path.Combine(temp.Path, "One Piece - 1071.mkv"), temp.Path, OrganizerRootKind.Inbox);

        Assert.Null(parsed.AbsoluteNumber);
        Assert.Null(parsed.EpisodeNumber);
        Assert.NotEqual(MediaClass.Episode, MediaClassifier.Classify(parsed, OrganizerRootKind.Inbox).Class);
    }

    [Fact]
    public void EpisodeNameReadsSeriesSeasonAndEpisodeFromFolderAndFilename()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "Breaking Bad (2008)", "Season 01", "Breaking.Bad.S01E02.Cat's.in.the.Bag.mkv");
        var parsed = new MediaNameParser().Parse(path, temp.Path, OrganizerRootKind.Tv);

        Assert.Equal("Breaking Bad", parsed.Title);
        Assert.Equal(2008, parsed.Year);
        Assert.Equal(1, parsed.SeasonNumber);
        Assert.Equal(2, parsed.EpisodeNumber);
        Assert.Equal(MediaClass.Episode, MediaClassifier.Classify(parsed, OrganizerRootKind.Tv).Class);
    }

    [Fact]
    public void MultiEpisodeNameKeepsTheEndingEpisodeNumber()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "Sample Show (2024)", "Season 01", "Sample.Show.S01E01-E02.mkv");
        var parsed = new MediaNameParser().Parse(path, temp.Path, OrganizerRootKind.Tv);

        Assert.Equal(1, parsed.SeasonNumber);
        Assert.Equal(1, parsed.EpisodeNumber);
        Assert.Equal(2, parsed.EpisodeNumberEnd);
        Assert.Equal(MediaClass.Episode, MediaClassifier.Classify(parsed, OrganizerRootKind.Tv).Class);
    }

    [Fact]
    public void SeasonZeroNameIsClassifiedAsSpecial()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "Sample Show (2024)", "Specials", "Sample.Show.S00E01.mkv");
        var parsed = new MediaNameParser().Parse(path, temp.Path, OrganizerRootKind.Tv);

        Assert.Equal(0, parsed.SeasonNumber);
        Assert.Equal(1, parsed.EpisodeNumber);
        Assert.Equal(MediaClass.Special, MediaClassifier.Classify(parsed, OrganizerRootKind.Tv).Class);
    }

    [Fact]
    public void UnknownVideoInTvRootDoesNotBecomeMovie()
    {
        var parsed = new ParsedMediaName { Title = "Unnumbered Show" };

        Assert.Equal(MediaClass.Unknown, MediaClassifier.Classify(parsed, OrganizerRootKind.Tv).Class);
        Assert.Equal(MediaClass.Movie, MediaClassifier.Classify(parsed, OrganizerRootKind.Movies).Class);
    }
}
