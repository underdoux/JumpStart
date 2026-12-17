using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

/// <summary>
/// Soak test of automatic mode (the Phase 8 exit criterion): many slow downloads arrive in the inbox over ten simulated
/// hours, with stalls, repeated change events and the 10-minute rescan. It drives the real queue, stability monitor,
/// pipeline and approval service the way <see cref="InboxWatcherService"/> does, with a fake clock and fake files.
/// </summary>
public sealed class InboxSoakTests
{
    private const long Megabyte = 1024L * 1024L;
    private static readonly DateTimeOffset _start = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _tick = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _scanInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _length = TimeSpan.FromHours(10);
    private static readonly string _inbox = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "soak-inbox"));

    [Theory]
    [InlineData(20261218)]
    [InlineData(7)]
    [InlineData(424242)]
    public async Task SlowDownloads_AreNeverHandedOnEarly_AndEachIsPlannedOnce(int seed)
    {
        var random = new Random(seed);
        var clock = new ManualClock(_start);
        var probe = new SimulatedInbox();
        var planner = new CountingPlanner();
        var plans = new PlanRegistry();
        var review = new InboxReviewService(planner, plans, probe, clock, NullLogger<InboxReviewService>.Instance);
        var gate = new CheckingHandler(probe, review);
        var monitor = new FileStabilityMonitor(new FakeConfigurationAccessor(new PluginConfiguration()), probe, clock);
        var pipeline = new InboxPipeline(monitor, gate, clock);
        var queue = new InboxWorkChannel(1000);
        var downloads = CreateDownloads(random, probe);
        var ct = TestContext.Current.CancellationToken;

        var nextScan = _start;
        var newFilesPlanned = 0;
        Guid? lastPlan = null;
        while (clock.GetUtcNow() < _start + _length)
        {
            var now = clock.GetUtcNow();
            foreach (var download in downloads)
            {
                for (var writes = download.Advance(now, random); writes > 0; writes--)
                {
                    // A real watcher raises several Changed events for one write.
                    queue.TryEnqueue(download.Path);
                    queue.TryEnqueue(download.Path);
                }
            }

            if (now >= nextScan)
            {
                nextScan = now + _scanInterval;
                foreach (var path in probe.Paths)
                {
                    queue.TryEnqueue(path);
                }
            }

            foreach (var path in pipeline.TakeDue())
            {
                queue.TryEnqueue(path);
            }

            while (queue.Count > 0)
            {
                var path = await queue.DequeueAsync(ct);
                try
                {
                    await pipeline.ProcessAsync(path, ct);
                }
                finally
                {
                    queue.Release(path);
                }
            }

            if (await review.PrepareIfDueAsync(ct) && review.Latest is { } latest && latest.PlanId != lastPlan)
            {
                lastPlan = latest.PlanId;
                newFilesPlanned += latest.NewFiles;
            }

            clock.Advance(_tick);
        }

        Assert.All(downloads, d => Assert.True(d.Finished, $"{d.Path} did not finish in the simulation."));
        Assert.Empty(gate.Early);
        Assert.Equal(downloads.Select(d => d.Path).Order(), gate.Handed.Distinct().Order());
        Assert.Equal(downloads.Count, newFilesPlanned);
        Assert.Equal(0, review.WaitingCount);
        Assert.Null(review.LastError);
        Assert.InRange(planner.Calls, 1, downloads.Count);
        Assert.NotNull(plans.Get(lastPlan!.Value));
    }

    private static List<Download> CreateDownloads(Random random, SimulatedInbox probe)
    {
        var downloads = new List<Download>();
        var kinds = Enum.GetValues<DownloadKind>();
        for (var i = 0; i < 24; i++)
        {
            var kind = kinds[i % kinds.Length];
            downloads.Add(new Download(
                probe,
                Path.Combine(_inbox, $"Movie.{1990 + i}.{kind}.mkv"),
                kind,
                startAt: _start + TimeSpan.FromMinutes(random.Next(0, 180)),
                totalBytes: random.Next(200, 4000) * Megabyte));
        }

        return downloads;
    }

    /// <summary>How a download client shows that it is still writing.</summary>
    private enum DownloadKind
    {
        /// <summary>A partial-download marker (".part" and similar) until the end, with stalls of up to 45 minutes.</summary>
        Marker,

        /// <summary>Holds the file open until the end, with stalls of up to 45 minutes.</summary>
        HeldOpen,

        /// <summary>No marker and no open handle; pauses stay under the 60-second settle delay.</summary>
        Bare,
    }

    private sealed class Download(SimulatedInbox inbox, string path, DownloadKind kind, DateTimeOffset startAt, long totalBytes)
    {
        private long _written;
        private DateTimeOffset _nextWrite = startAt;

        public string Path { get; } = path;

        public bool Finished { get; private set; }

        /// <summary>Writes what is due by <paramref name="now"/> and returns the number of writes.</summary>
        public int Advance(DateTimeOffset now, Random random)
        {
            var writes = 0;
            while (!Finished && now >= _nextWrite)
            {
                _written = Math.Min(totalBytes, _written + (random.Next(4, 64) * Megabyte));
                Finished = _written == totalBytes;
                inbox.Write(Path, _written, now, incomplete: !Finished && kind == DownloadKind.Marker, open: !Finished && kind == DownloadKind.HeldOpen, finished: Finished);
                writes++;
                _nextWrite = now + NextGap(random);
            }

            return writes;
        }

        private TimeSpan NextGap(Random random)
        {
            if (kind != DownloadKind.Bare && random.Next(0, 20) == 0)
            {
                return TimeSpan.FromMinutes(random.Next(2, 46));
            }

            return TimeSpan.FromSeconds(random.Next(5, kind == DownloadKind.Bare ? 50 : 120));
        }
    }

    /// <summary>The inbox as the probe sees it, and whether each download has finished.</summary>
    private sealed class SimulatedInbox : IFileProbe
    {
        private readonly Dictionary<string, (FileSnapshot Snapshot, bool Open, bool Finished)> _files = new(StringComparer.Ordinal);

        public IReadOnlyList<string> Paths => [.. _files.Keys];

        public void Write(string path, long length, DateTimeOffset at, bool incomplete, bool open, bool finished)
            => _files[path] = (new FileSnapshot(length, at, incomplete), open, finished);

        public bool IsFinished(string path) => _files.TryGetValue(path, out var file) && file.Finished;

        public FileSnapshot? Probe(string path) => _files.TryGetValue(path, out var file) ? file.Snapshot : null;

        public bool IsFreeOfWriters(string path) => !_files.TryGetValue(path, out var file) || !file.Open;
    }

    /// <summary>Records every file handed to the approval service, and any that were still downloading.</summary>
    private sealed class CheckingHandler(SimulatedInbox inbox, IStableFileHandler next) : IStableFileHandler
    {
        public List<string> Handed { get; } = [];

        public List<string> Early { get; } = [];

        public Task HandleAsync(string path, CancellationToken cancellationToken)
        {
            Handed.Add(path);
            if (!inbox.IsFinished(path))
            {
                Early.Add(path);
            }

            return next.HandleAsync(path, cancellationToken);
        }
    }

    private sealed class CountingPlanner : OrganizationPlanner
    {
        public CountingPlanner()
            : base(new ThrowingEnricher(), new FakeConfigurationAccessor(new PluginConfiguration()))
        {
        }

        public int Calls { get; private set; }

        public override Task<OrganizationPlan> PlanConfiguredRootAsync(OrganizerRootKind rootKind, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new OrganizationPlan
            {
                Id = Guid.NewGuid(),
                RootKind = rootKind,
                RootPath = _inbox,
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [],
            });
        }
    }

    private sealed class ThrowingEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
