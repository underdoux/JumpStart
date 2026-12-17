using System;
using System.IO;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Scanner;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class IncompleteDownloadMarkersTests
{
    [Fact]
    public void FinishedFileHasNoMarker()
    {
        using var temp = new TempDirectory();
        var movie = Write(temp.Combine("Movie.2020.mkv"));

        Assert.False(IncompleteDownloadMarkers.IsIncompleteOnDisk(movie));
    }

    [Theory]
    [InlineData("Movie.2020.mkv.part")]
    [InlineData("Movie.2020.mkv.!qB")]
    [InlineData("Movie.2020.mkv.crdownload")]
    public void PartialExtensionIsIncomplete(string name)
    {
        using var temp = new TempDirectory();

        Assert.True(IncompleteDownloadMarkers.IsIncompleteOnDisk(Write(temp.Combine(name))));
    }

    [Theory]
    [InlineData("Movie.2020.mkv.aria2")]
    [InlineData("MOVIE.2020.MKV.PART")]
    public void SiblingMarkerIsIncomplete(string sibling)
    {
        using var temp = new TempDirectory();
        var movie = Write(temp.Combine("Movie.2020.mkv"));
        Write(temp.Combine(sibling));

        Assert.True(IncompleteDownloadMarkers.IsIncompleteOnDisk(movie));
    }

    [Fact]
    public void FileInsideUnpackFolderIsIncomplete()
    {
        using var temp = new TempDirectory();
        var movie = Write(temp.Combine("_UNPACK_Movie.2020", "Movie.2020.mkv"));

        Assert.True(IncompleteDownloadMarkers.IsIncompleteOnDisk(movie));
    }

    [Fact]
    public void RealProbeReadsSizeAndMarkersWithoutChangingTheFile()
    {
        using var temp = new TempDirectory();
        var movie = Write(temp.Combine("Movie.2020.mkv"), 1234);
        var before = File.GetLastWriteTimeUtc(movie);
        var probe = new FileSystemFileProbe();

        var snapshot = probe.Probe(movie);

        Assert.NotNull(snapshot);
        Assert.Equal(1234, snapshot.Length);
        Assert.False(snapshot.HasIncompleteMarker);
        Assert.True(probe.IsFreeOfWriters(movie));
        Assert.Equal(before, File.GetLastWriteTimeUtc(movie));
        Assert.Null(probe.Probe(temp.Combine("missing.mkv")));
    }

    [Fact]
    public void RealProbeReportsWriterOnWindows()
    {
        using var temp = new TempDirectory();
        var movie = Write(temp.Combine("Movie.2020.mkv"));
        var probe = new FileSystemFileProbe();

        using (new FileStream(movie, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            // Windows enforces sharing, so a held write handle shows. Other systems only use the unchanged checks.
            Assert.Equal(!OperatingSystem.IsWindows(), probe.IsFreeOfWriters(movie));
        }

        Assert.True(probe.IsFreeOfWriters(movie));
    }

    private static string Write(string path, int length = 16)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }
}
