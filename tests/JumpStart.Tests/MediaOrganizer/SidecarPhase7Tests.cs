using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.MediaOrganizer.Scanner;
using JumpStart.Ratings;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer;

public sealed class SidecarPhase7Tests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Scan_FolderLevelArtworkInSingleVideoFolder_AttachesToTheVideo()
    {
        var folder = _temp.Combine("Movie (2024)");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "movie.mkv"), "v");
        File.WriteAllText(Path.Combine(folder, "poster.jpg"), "p");
        File.WriteAllText(Path.Combine(folder, "fanart.jpg"), "f");

        var scan = new MediaScanner(new NamingOptions()).Scan(_temp.Path, 100, TestContext.Current.CancellationToken);

        var video = Assert.Single(scan.Videos);
        Assert.Equal(2, video.Sidecars.Count);
        Assert.Contains(video.Sidecars, s => s.Name == "poster.jpg");
        Assert.Contains(video.Sidecars, s => s.Name == "fanart.jpg");
    }

    [Fact]
    public void Scan_MultiVideoFolder_LeavesFolderArtworkOrphaned()
    {
        var folder = _temp.Combine("Versions");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "movie.mkv"), "v");
        File.WriteAllText(Path.Combine(folder, "movie.2160p.mkv"), "v");
        File.WriteAllText(Path.Combine(folder, "poster.jpg"), "p");

        var scan = new MediaScanner(new NamingOptions()).Scan(_temp.Path, 100, TestContext.Current.CancellationToken);

        Assert.All(scan.Videos, v => Assert.Empty(v.Sidecars));
        Assert.Contains(scan.OrphanSidecars, o => o.Name == "poster.jpg");
    }

    [Fact]
    public void Scan_TrickplayFolder_IsSkippedWithReason()
    {
        var folder = _temp.Combine("Movie (2024)");
        Directory.CreateDirectory(Path.Combine(folder, "movie.trickplay", "1"));
        File.WriteAllText(Path.Combine(folder, "movie.mkv"), "v");
        File.WriteAllText(Path.Combine(folder, "movie.trickplay", "1", "1.jpg"), "t");

        var scan = new MediaScanner(new NamingOptions()).Scan(_temp.Path, 100, TestContext.Current.CancellationToken);

        Assert.Contains(scan.Skipped, s => s.Path.EndsWith("movie.trickplay", StringComparison.Ordinal) && s.Reason == ScanSkipReason.TrickplayFolder);
    }

    [Fact]
    public async Task Plan_IncludesSidecarAndFolderArtworkSteps()
    {
        var root = _temp.Combine("movies");
        var inbox = Path.Combine(root, "inbox");
        Directory.CreateDirectory(inbox);
        File.WriteAllText(Path.Combine(inbox, "movie.mkv"), "v");
        File.WriteAllText(Path.Combine(inbox, "movie.en.srt"), "s");
        File.WriteAllText(Path.Combine(inbox, "poster.jpg"), "p");

        var plan = await CreatePlanner(root).PlanConfiguredRootAsync(OrganizerRootKind.Movies, TestContext.Current.CancellationToken);
        var item = Assert.Single(plan.Items, i => i.Status == PlanItemStatus.Ready);
        var moveSteps = item.Steps.Where(s => s.Kind == PlanStepKind.MoveFile).ToList();

        Assert.Equal(3, moveSteps.Count);
        Assert.Contains(moveSteps, s => s.DestinationPath.EndsWith(".srt", StringComparison.Ordinal));
        Assert.Contains(moveSteps, s => s.DestinationPath.EndsWith(".jpg", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_MovesSidecarsInOneJournaledOperation()
    {
        var root = _temp.Combine("movies");
        var inbox = Path.Combine(root, "inbox");
        Directory.CreateDirectory(inbox);
        File.WriteAllText(Path.Combine(inbox, "movie.mkv"), "v");
        File.WriteAllText(Path.Combine(inbox, "movie.en.srt"), "s");
        File.WriteAllText(Path.Combine(inbox, "poster.jpg"), "p");

        var plan = await CreatePlanner(root).PlanConfiguredRootAsync(OrganizerRootKind.Movies, TestContext.Current.CancellationToken);
        var item = Assert.Single(plan.Items, i => i.Status == PlanItemStatus.Ready);

        using var database = new JumpStartDatabase(_temp.Combine("data", "db.sqlite"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await database.InitializeAsync(TestContext.Current.CancellationToken);
        using var service = new SafeFileOperationService(
            new SqliteOperationJournal(database, TimeProvider.System),
            new FixedConfig(new PluginConfiguration { MoviesRootPath = root, DryRun = false }),
            new NoOpFileOperationGateway());

        var result = await service.ExecuteAsync(plan, item, approved: true, TestContext.Current.CancellationToken);

        Assert.Equal(OperationState.Completed, result.State);
        var directory = Path.GetDirectoryName(item.DestinationPath)!;
        Assert.True(File.Exists(item.DestinationPath));
        Assert.True(File.Exists(Path.Combine(directory, "poster.jpg")));
        Assert.False(File.Exists(Path.Combine(inbox, "poster.jpg")));
    }

    private static OrganizationPlanner CreatePlanner(string root)
        => new(new MovieEnricher(), new FixedConfig(new PluginConfiguration { MoviesRootPath = root, MinimumConfidence = 0 }));

    private sealed class FixedConfig : IPluginConfigurationAccessor
    {
        public FixedConfig(PluginConfiguration current) => Current = current;

        public PluginConfiguration Current { get; }
    }

    /// <summary>Always identifies the query as a movie with an exact-confidence TMDB match.</summary>
    private sealed class MovieEnricher : IMetadataEnricher
    {
        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<EnrichmentResult?>(new EnrichmentResult
            {
                SubjectKey = "movie:tmdb:12345",
                Confidence = new ConfidenceScore(97),
                IdentifiedById = true,
                Metadata = new MergedMetadata(Record(), []),
                Ratings = [],
                UnifiedScore = new UnifiedScoreResult(null, [], 0),
            });

        public Task<System.Collections.Generic.IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ScoredCandidate>>([]);

        public Task<System.Collections.Generic.IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ArtworkCandidate>>([]);

        private static ProviderRecord Record()
            => new()
            {
                Source = MetadataSource.Tmdb,
                Kind = MediaKind.Movie,
                Title = "Movie",
                PremiereDate = new DateOnly(2024, 1, 1),
                Ids = new ExternalIds { Tmdb = "12345" },
            };
    }
}
