using System;
using System.IO;
using System.Linq;
using System.Threading;
using Emby.Naming.Common;
using JumpStart.Core.Enums;
using JumpStart.MediaOrganizer.Scanner;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer;

public sealed class MediaScannerTests
{
    [Fact]
    public void ScanGroupsSidecarsAndSkipsIncompleteDownloads()
    {
        using var temp = new TempDirectory();
        var movie = temp.Combine("Film", "The.Matrix.1999.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(movie)!);
        File.WriteAllText(movie, "video");
        File.WriteAllText(temp.Combine("Film", "The.Matrix.1999.en.forced.srt"), "subtitle");
        File.WriteAllText(temp.Combine("Film", "The.Matrix.1999.nfo"), "nfo");
        File.WriteAllText(temp.Combine("Film", "unmatched.srt"), "orphan");
        File.WriteAllText(temp.Combine("Film", "partial.mkv"), "partial");
        File.WriteAllText(temp.Combine("Film", "partial.mkv.part"), "marker");

        var scanner = new MediaScanner(new NamingOptions());
        var result = scanner.Scan(temp.Path, 100, TestContext.Current.CancellationToken);

        var video = Assert.Single(result.Videos);
        Assert.Equal(movie, video.File.Path);
        Assert.Equal(2, video.Sidecars.Count);
        Assert.Contains(result.OrphanSidecars, f => f.Name == "unmatched.srt");
        Assert.Contains(result.Skipped, s => s.Path.EndsWith("partial.mkv", System.StringComparison.Ordinal) && s.Reason == ScanSkipReason.IncompleteDownload);
        Assert.DoesNotContain(result.Videos.Select(v => v.File.Name), name => name.StartsWith("partial", System.StringComparison.Ordinal));
    }

    [Fact]
    public void ScanIdentifiesJellyfinStackedMovieParts()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.Combine("Sample Movie (2020) - cd1.mkv"), "part one");
        File.WriteAllText(temp.Combine("Sample Movie (2020) - cd2.mkv"), "part two");

        var result = new MediaScanner(new NamingOptions()).Scan(temp.Path, 100, TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Videos.Count);
        Assert.All(result.Videos, video => Assert.NotNull(video.StackName));
        Assert.Equal(new int?[] { 1, 2 }, result.Videos.Select(video => video.Part).OrderBy(part => part).ToArray());
    }

    [Fact]
    public void ScanDoesNotDescendPastMaximumDepth()
    {
        using var temp = new TempDirectory();
        var deepest = temp.Path;
        for (var depth = 1; depth <= MediaScanner.MaxDepth + 1; depth++)
        {
            deepest = Path.Combine(deepest, "level" + depth);
            Directory.CreateDirectory(deepest);
        }

        var result = new MediaScanner(new NamingOptions()).Scan(temp.Path, 100, TestContext.Current.CancellationToken);

        Assert.Contains(result.Skipped, skip => skip.Reason == ScanSkipReason.TooDeep && skip.Path == deepest);
        Assert.Empty(result.Videos);
    }

    [Fact]
    public void ScanSkipsSymbolicLinksInsteadOfTraversingOutsideRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        using var external = new TempDirectory();
        File.WriteAllText(external.Combine("outside.mkv"), "video");
        var link = temp.Combine("outside-link");
        Directory.CreateSymbolicLink(link, external.Path);

        var result = new MediaScanner(new NamingOptions()).Scan(temp.Path, 100, TestContext.Current.CancellationToken);

        Assert.Contains(result.Skipped, skip => skip.Path == link && skip.Reason == ScanSkipReason.SymbolicLink);
        Assert.Empty(result.Videos);
    }

    [Fact]
    public void ScanReportsDirectoriesThatCannotBeRead()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            return;
        }

        using var temp = new TempDirectory();
        var inaccessible = Directory.CreateDirectory(temp.Combine("private")).FullName;
        File.SetUnixFileMode(inaccessible, UnixFileMode.None);
        try
        {
            var result = new MediaScanner(new NamingOptions()).Scan(temp.Path, 100, TestContext.Current.CancellationToken);

            Assert.Contains(result.Skipped, skip => skip.Path == inaccessible && skip.Reason == ScanSkipReason.Inaccessible);
        }
        finally
        {
            File.SetUnixFileMode(inaccessible, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
