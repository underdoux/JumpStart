using System;
using System.Collections.Generic;
using System.IO;
using JumpStart.Configuration;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class FileStabilityMonitorTests
{
    private const long Megabyte = 1024L * 1024L;
    private static readonly DateTimeOffset _start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string _path = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "inbox", "Movie.2020.mkv"));

    [Fact]
    public void FileBecomesStableAfterRequiredChecksAndSettleDelay()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));

        var first = monitor.Check(_path);
        Assert.Equal(FileStabilityStatus.Changing, first.Status);
        Assert.Equal(1, first.UnchangedChecks);
        Assert.Equal(_start.AddSeconds(20), first.NextCheckAt);

        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(FileStabilityStatus.Changing, monitor.Check(_path).Status);

        clock.Advance(TimeSpan.FromSeconds(20));
        var settling = monitor.Check(_path);
        Assert.Equal(FileStabilityStatus.Settling, settling.Status);
        Assert.Equal(3, settling.UnchangedChecks);
        Assert.Equal(_start.AddSeconds(60), settling.NextCheckAt);

        clock.Advance(TimeSpan.FromSeconds(20));
        var stable = monitor.Check(_path);
        Assert.True(stable.IsStable);
        Assert.Null(stable.NextCheckAt);
    }

    [Fact]
    public void ChecksCloserThanTheIntervalDoNotCount()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));

        for (var i = 0; i < 4; i++)
        {
            var result = monitor.Check(_path);
            Assert.Equal(FileStabilityStatus.Changing, result.Status);
            Assert.Equal(1, result.UnchangedChecks);
            clock.Advance(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void GrowingFileStartsCountingAgain()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 100 * Megabyte, _start);
        monitor.Check(_path);
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(2, monitor.Check(_path).UnchangedChecks);

        clock.Advance(TimeSpan.FromSeconds(20));
        probe.Set(_path, 200 * Megabyte, clock.GetUtcNow());
        var result = monitor.Check(_path);

        Assert.Equal(FileStabilityStatus.Changing, result.Status);
        Assert.Equal(1, result.UnchangedChecks);
    }

    [Fact]
    public void ChangedModificationTimeAloneStartsCountingAgain()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        monitor.Check(_path);
        clock.Advance(TimeSpan.FromSeconds(20));
        monitor.Check(_path);

        clock.Advance(TimeSpan.FromSeconds(20));
        probe.Set(_path, 700 * Megabyte, clock.GetUtcNow());

        Assert.Equal(1, monitor.Check(_path).UnchangedChecks);
    }

    [Fact]
    public void IncompleteMarkerBlocksAndResetsTheCount()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        monitor.Check(_path);
        clock.Advance(TimeSpan.FromSeconds(20));
        monitor.Check(_path);

        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10), incomplete: true);
        clock.Advance(TimeSpan.FromSeconds(20));
        var blocked = monitor.Check(_path);
        Assert.Equal(FileStabilityStatus.IncompleteDownload, blocked.Status);
        Assert.False(blocked.IsStable);

        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(1, monitor.Check(_path).UnchangedChecks);
    }

    [Fact]
    public void SmallFileIsReportedOnlyOnceOtherwiseStable()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 10 * Megabyte, _start.AddMinutes(-10));

        Assert.Equal(FileStabilityStatus.Changing, monitor.Check(_path).Status);
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(20));
            monitor.Check(_path);
        }

        var result = monitor.Check(_path);
        Assert.Equal(FileStabilityStatus.TooSmall, result.Status);
        Assert.Null(result.NextCheckAt);
    }

    [Fact]
    public void FileHeldOpenByAnotherProgramIsInUse()
    {
        var (monitor, probe, clock) = Create(new PluginConfiguration { FileStabilityChecks = 1, FileSettleDelaySeconds = 0 });
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        probe.HasWriter = true;

        var held = monitor.Check(_path);
        Assert.Equal(FileStabilityStatus.InUse, held.Status);
        Assert.Equal(_start.AddSeconds(20), held.NextCheckAt);

        probe.HasWriter = false;
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(monitor.Check(_path).IsStable);
    }

    [Fact]
    public void MissingFileIsForgotten()
    {
        var (monitor, probe, _) = Create();
        probe.Set(_path, 700 * Megabyte, _start);
        monitor.Check(_path);
        Assert.Equal(1, monitor.TrackedCount);

        probe.Remove(_path);

        Assert.Equal(FileStabilityStatus.Missing, monitor.Check(_path).Status);
        Assert.Equal(0, monitor.TrackedCount);
    }

    [Fact]
    public void ForgetStartsOver()
    {
        var (monitor, probe, clock) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        monitor.Check(_path);
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(2, monitor.Check(_path).UnchangedChecks);

        monitor.Forget(_path);
        clock.Advance(TimeSpan.FromSeconds(20));

        Assert.Equal(1, monitor.Check(_path).UnchangedChecks);
    }

    [Fact]
    public void ModificationTimeInTheFutureDoesNotHoldTheFileBack()
    {
        var (monitor, probe, clock) = Create(new PluginConfiguration { FileStabilityChecks = 1, FileSettleDelaySeconds = 60 });
        probe.Set(_path, 700 * Megabyte, _start.AddDays(1));

        var result = monitor.Check(_path);

        Assert.Equal(FileStabilityStatus.Settling, result.Status);
        Assert.Equal(_start.AddSeconds(60), result.NextCheckAt);
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True(monitor.Check(_path).IsStable);
    }

    [Fact]
    public void SettingsAreReadOnEveryCheck()
    {
        var configuration = new PluginConfiguration();
        var (monitor, probe, _) = Create(configuration);
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        Assert.Equal(FileStabilityStatus.Changing, monitor.Check(_path).Status);

        configuration.FileStabilityChecks = 1;
        configuration.FileSettleDelaySeconds = 0;

        Assert.True(monitor.Check(_path).IsStable);
    }

    private static (FileStabilityMonitor Monitor, FakeFileProbe Probe, ManualClock Clock) Create(PluginConfiguration? configuration = null)
    {
        var probe = new FakeFileProbe();
        var clock = new ManualClock(_start);
        return (new FileStabilityMonitor(new FakeConfigurationAccessor(configuration), probe, clock), probe, clock);
    }

    private sealed class FakeFileProbe : IFileProbe
    {
        private readonly Dictionary<string, FileSnapshot> _files = new(StringComparer.Ordinal);

        public bool HasWriter { get; set; }

        public void Set(string path, long length, DateTimeOffset lastWrite, bool incomplete = false)
            => _files[path] = new FileSnapshot(length, lastWrite, incomplete);

        public void Remove(string path) => _files.Remove(path);

        public FileSnapshot? Probe(string path) => _files.GetValueOrDefault(path);

        public bool IsFreeOfWriters(string path) => !HasWriter;
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
