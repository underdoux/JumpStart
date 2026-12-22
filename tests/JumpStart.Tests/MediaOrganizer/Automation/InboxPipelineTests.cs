using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class InboxPipelineTests
{
    private const long Megabyte = 1024L * 1024L;
    private static readonly DateTimeOffset _start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string _path = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "inbox", "Movie.2020.mkv"));

    [Fact]
    public async Task ChannelDropsAPathAlreadyQueued()
    {
        var channel = new InboxWorkChannel(10);

        Assert.True(channel.TryEnqueue(_path));
        Assert.False(channel.TryEnqueue(_path));
        var taken = await channel.DequeueAsync(TestContext.Current.CancellationToken);
        Assert.Equal(_path, taken);
        channel.Release(taken);

        Assert.Equal(0, channel.Count);
        Assert.True(channel.TryEnqueue(_path));
        Assert.Equal(1, channel.Count);
    }

    [Fact]
    public async Task ChannelRunsAPathAgain_WhenItIsOfferedWhileBeingProcessed()
    {
        // A recheck that falls due while the same file is still being checked must not be lost.
        var channel = new InboxWorkChannel(10);
        var ct = TestContext.Current.CancellationToken;
        Assert.True(channel.TryEnqueue(_path));
        var taken = await channel.DequeueAsync(ct);

        Assert.True(channel.TryEnqueue(_path));
        Assert.False(channel.TryEnqueue(_path));
        Assert.Equal(1, channel.Count);

        channel.Release(taken);

        Assert.Equal(1, channel.Count);
        Assert.Equal(_path, await channel.DequeueAsync(ct));
    }

    [Fact]
    public void FullChannelDropsInsteadOfWaiting()
    {
        var channel = new InboxWorkChannel(2);

        Assert.True(channel.TryEnqueue(_path + "1"));
        Assert.True(channel.TryEnqueue(_path + "2"));
        Assert.False(channel.TryEnqueue(_path + "3"));
        Assert.Equal(2, channel.Count);
    }

    [Fact]
    public async Task GrowingFileIsRecheckedUntilStableThenHandedOnOnce()
    {
        var (pipeline, probe, clock, handler) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(FileStabilityStatus.Changing, await pipeline.ProcessAsync(_path, ct));
        Assert.Equal(1, pipeline.PendingCount);
        Assert.Empty(pipeline.TakeDue());

        var seen = new List<FileStabilityStatus>();
        for (var i = 0; i < 10 && handler.Paths.IsEmpty; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(20));
            foreach (var due in pipeline.TakeDue())
            {
                seen.Add(await pipeline.ProcessAsync(due, ct));
            }
        }

        Assert.Equal([FileStabilityStatus.Changing, FileStabilityStatus.Settling, FileStabilityStatus.Stable], seen);
        Assert.Equal([_path], handler.Paths);
        Assert.Equal(0, pipeline.PendingCount);
    }

    [Fact]
    public async Task MissingFileIsDroppedWithoutReachingTheHandler()
    {
        var (pipeline, probe, clock, handler) = Create();
        probe.Set(_path, 700 * Megabyte, _start);
        var ct = TestContext.Current.CancellationToken;
        await pipeline.ProcessAsync(_path, ct);

        probe.Remove(_path);
        clock.Advance(TimeSpan.FromSeconds(20));
        foreach (var due in pipeline.TakeDue())
        {
            Assert.Equal(FileStabilityStatus.Missing, await pipeline.ProcessAsync(due, ct));
        }

        Assert.Equal(0, pipeline.PendingCount);
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task ArrivingFilesAreListedWithTheirNextCheck_AndReportedByTheApi()
    {
        var (pipeline, probe, _, _) = Create();
        probe.Set(_path, 700 * Megabyte, _start.AddMinutes(-10));
        await pipeline.ProcessAsync(_path, TestContext.Current.CancellationToken);

        var pending = Assert.Single(pipeline.GetPending());
        Assert.Equal(_path, pending.Key);
        Assert.True(pending.Value > _start);

        var controller = new OrganizationController(null!, null!, null!, new PlanRegistry(), pipeline: pipeline);
        var response = Assert.IsType<InboxReviewResponse>((await controller.GetInboxReview(CancellationToken.None)).Value);
        Assert.Equal(1, response.ArrivingFiles);
        var listed = Assert.Single(response.Arriving);
        Assert.Equal(_path, listed.Path);
        Assert.Equal(pending.Value, listed.NextCheckAt);
        Assert.Empty(response.Waiting);
    }

    [Fact]
    public async Task ClearForgetsScheduledChecks()
    {
        var (pipeline, probe, _, _) = Create();
        probe.Set(_path, 700 * Megabyte, _start);
        await pipeline.ProcessAsync(_path, TestContext.Current.CancellationToken);

        pipeline.Clear();

        Assert.Equal(0, pipeline.PendingCount);
    }

    private static (InboxPipeline Pipeline, FakeProbe Probe, ManualClock Clock, RecordingHandler Handler) Create()
    {
        var probe = new FakeProbe();
        var clock = new ManualClock(_start);
        var handler = new RecordingHandler();
        var monitor = new FileStabilityMonitor(new FakeConfigurationAccessor(), probe, clock);
        return (new InboxPipeline(monitor, handler, clock), probe, clock, handler);
    }

    internal sealed class RecordingHandler : IStableFileHandler
    {
        public ConcurrentQueue<string> Paths { get; } = new();

        public Task HandleAsync(string path, CancellationToken cancellationToken)
        {
            Paths.Enqueue(path);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProbe : IFileProbe
    {
        private readonly Dictionary<string, FileSnapshot> _files = new(StringComparer.Ordinal);

        public void Set(string path, long length, DateTimeOffset lastWrite) => _files[path] = new FileSnapshot(length, lastWrite, false);

        public void Remove(string path) => _files.Remove(path);

        public FileSnapshot? Probe(string path) => _files.GetValueOrDefault(path);

        public bool IsFreeOfWriters(string path) => true;
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
