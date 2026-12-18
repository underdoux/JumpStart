using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.MediaOrganizer.NamingTemplates;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Ratings;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer;

public sealed class OrganizationPlannerTests
{
    [Fact]
    public async Task MoviePlanIncludesFolderMoveAndMatchingSidecarWithoutChangingDisk()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("movie_final_1080p.mkv");
        var subtitle = temp.Combine("movie_final_1080p.en.srt");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(subtitle, "subtitle", TestContext.Current.CancellationToken);
        var enricher = new FixedEnricher(Record("The Matrix", 1999, "603"), 100);
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.True(enricher.LastQuery!.CompareRuntime);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(Path.Combine(temp.Path, "The Matrix (1999)", "The Matrix (1999) - 1080p.mkv"), item.DestinationPath);
        Assert.Contains(item.Steps, s => s.Kind == PlanStepKind.CreateDirectory);
        Assert.Contains(item.Steps, s => s.SourcePath == source && s.Kind == PlanStepKind.MoveFile);
        Assert.Contains(item.Steps, s => s.SourcePath == subtitle && s.DestinationPath.EndsWith(".en.srt", StringComparison.Ordinal));
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(subtitle));
        Assert.Equal(2, Directory.GetFiles(temp.Path).Length);
    }

    [Fact]
    public async Task UnreachableProviderBlocksItemsWithoutFailingThePlan()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.mkv"), "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(temp.Combine("Heat.1995.mkv"), "video", TestContext.Current.CancellationToken);
        var enricher = new UnreachableEnricher();
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        Assert.Equal(2, plan.Items.Count);
        Assert.All(plan.Items, item =>
        {
            Assert.Equal(PlanItemStatus.Blocked, item.Status);
            Assert.Empty(item.Steps);
            Assert.Contains("could not be reached", Assert.Single(item.Reasons), StringComparison.Ordinal);
        });
        Assert.Equal(1, enricher.Calls);
        Assert.Equal(2, Directory.GetFiles(temp.Path).Length);
    }

    [Fact]
    public async Task MoviePlanRequiresReviewWhenConfidenceIsBelowThreshold()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.mkv"), "video", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 80), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Empty(item.Steps);
    }

    [Fact]
    public async Task ProviderTitleCannotEscapeConfiguredRoot()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Movie.2020.mkv");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("../../outside", 2020, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.NotEqual(PlanItemStatus.Blocked, item.Status);
        Assert.StartsWith(temp.Path + Path.DirectorySeparatorChar, item.DestinationPath, StringComparison.Ordinal);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task ExistingDestinationIsReportedAndNeverOverwritten()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("The.Matrix.1999.1080p.mkv");
        await File.WriteAllTextAsync(source, "source", TestContext.Current.CancellationToken);
        var destFolder = Directory.CreateDirectory(temp.Combine("The Matrix (1999)")).FullName;
        var destination = Path.Combine(destFolder, "The Matrix (1999) - 1080p.mkv");
        await File.WriteAllTextAsync(destination, "existing", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items, i => i.SourcePath == source);
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Empty(item.Steps);
        Assert.Equal("source", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.Equal("existing", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EpisodePlanUsesSeriesFolderSeasonAndVerifiedEpisodeTitle()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Breaking Bad (2008)", "Season 01", "Breaking.Bad.S01E01.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "episode", TestContext.Current.CancellationToken);
        var episode = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Episode,
            Title = "Pilot",
            Ids = new ExternalIds { Tmdb = "1399" },
        };
        var enricher = new FixedEnricher(episode, 100);
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Tv, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(MediaKind.Series, enricher.Queries[0].Kind);
        Assert.Equal((1, 1), (enricher.Queries[0].SeasonNumber, enricher.Queries[0].EpisodeNumber)); // checked on each series candidate
        Assert.Equal(MediaKind.Episode, enricher.LastQuery!.Kind);
        Assert.False(enricher.LastQuery.CompareRuntime);
        Assert.Equal(1, enricher.LastQuery.SeasonNumber);
        Assert.Equal(1, enricher.LastQuery.EpisodeNumber);
        Assert.Equal(Path.Combine(temp.Path, "Breaking Bad (2008)", "Season 01", "Breaking Bad - S01E01 - Pilot.mkv"), item.DestinationPath);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
    }

    [Fact]
    public async Task EpisodeNamedByDateGetsItsSeasonAndEpisodeFromTheAirDate()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("The Daily Show", "The.Daily.Show.2021.01.04.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "episode", TestContext.Current.CancellationToken);
        var episode = new ProviderRecord { Source = MetadataSource.Tmdb, Kind = MediaKind.Episode, Title = "Guest Night", Ids = new ExternalIds { Tmdb = "2224" } };
        var enricher = new FixedEnricher(episode, 100) { FoundByDate = new EpisodeAddress(26, 45) };
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Tv, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(new DateOnly(2021, 1, 4), enricher.Queries[0].AirDate); // checked on each series candidate
        Assert.Equal(new DateOnly(2021, 1, 4), enricher.LastQuery!.AirDate);
        Assert.Null(enricher.LastQuery.EpisodeNumber);
        Assert.Equal(Path.Combine(temp.Path, "The Daily Show", "Season 26", "The Daily Show - S26E45 - Guest Night.mkv"), item.DestinationPath);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
    }

    [Fact]
    public async Task EpisodePlanCreatesEachMissingFolderLevelOutermostFirst()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Breaking.Bad.S01E01.mkv");
        await File.WriteAllTextAsync(source, "episode", TestContext.Current.CancellationToken);
        var episode = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Episode,
            Title = "Pilot",
            Ids = new ExternalIds { Tmdb = "1399" },
        };
        var planner = new OrganizationPlanner(new FixedEnricher(episode, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Tv, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.NotNull(item.DestinationPath);
        var expected = new List<string>();
        for (var folder = Path.GetDirectoryName(item.DestinationPath)!; !string.Equals(folder, temp.Path, StringComparison.Ordinal); folder = Path.GetDirectoryName(folder)!)
        {
            expected.Insert(0, folder);
        }

        Assert.True(expected.Count >= 2, "The episode destination should be at least two folders below the root.");
        var created = item.Steps.Where(step => step.Kind == PlanStepKind.CreateDirectory).Select(step => step.DestinationPath).ToList();
        Assert.Equal(expected, created);
        Assert.False(Directory.Exists(expected[0]));
    }

    [Fact]
    public async Task ConfiguredRootUsesSavedTemplatesAndScanLimit()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.mkv"), "video", TestContext.Current.CancellationToken);
        var configuration = new PluginConfiguration
        {
            MoviesRootPath = temp.Path,
            MovieFolderTemplate = "{Title} - {Year}",
            MaxScanFiles = 25,
        };
        var planner = new OrganizationPlanner(
            new FixedEnricher(Record("The Matrix", 1999, "603"), 100),
            new FakeConfigurationAccessor(configuration));

        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(Path.Combine(temp.Path, "The Matrix - 1999", "The Matrix (1999).mkv"), item.DestinationPath);
    }

    [Fact]
    public async Task ConfiguredRootItems_PlansOnlyTheNamedVideos()
    {
        using var temp = new TempDirectory();
        var added = temp.Combine("The.Matrix.1999.mkv");
        await File.WriteAllTextAsync(added, "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(temp.Combine("Other.Film.2001.mkv"), "video", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(
            new FixedEnricher(Record("The Matrix", 1999, "603"), 100),
            new FakeConfigurationAccessor(new PluginConfiguration { MoviesRootPath = temp.Path }));

        var plan = await planner.PlanConfiguredRootItemsAsync(OrganizerRootKind.Movies, [added, temp.Combine("missing.mkv")], TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(added, item.SourcePath);
        Assert.Equal(OrganizerRootKind.Movies, plan.RootKind);
    }

    [Fact]
    public async Task DifferentQualityVersionsPlanToSeparateNamesWithoutCollision()
    {
        using var temp = new TempDirectory();
        var existing = Path.Combine(temp.Path, "The Matrix (1999)", "The Matrix (1999) - 2160p.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllTextAsync(existing, "2160p", TestContext.Current.CancellationToken);
        var source = temp.Combine("The.Matrix.1999.1080p.mkv");
        await File.WriteAllTextAsync(source, "1080p", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items, i => i.SourcePath == source);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.EndsWith("The Matrix (1999) - 1080p.mkv", item.DestinationPath, StringComparison.Ordinal);
        Assert.Empty(item.Collisions);
        Assert.Equal("2160p", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnimeAbsoluteEpisodeWithoutVerifiedOrderingStaysInManualReview()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Anime Name", "Anime.Name - 153.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "episode", TestContext.Current.CancellationToken);
        var enricher = new FixedEnricher(Record("Anime Name", 2024, "999"), 100, rejectSeasonlessEpisodes: true);
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Anime, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(MediaClass.Episode, item.Class);
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Null(item.DestinationPath);
        Assert.Equal(153, enricher.Queries[1].EpisodeNumber);
        Assert.Null(enricher.Queries[1].SeasonNumber);
    }

    [Fact]
    public async Task SpecialEpisodeUsesSpecialsFolderAndS00Numbering()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Sample Show (2024)", "Specials", "Sample.Show.S00E01.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "special", TestContext.Current.CancellationToken);
        var special = new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Episode,
            Title = "Holiday Special",
            Ids = new ExternalIds { Tmdb = "42" },
        };
        var planner = new OrganizationPlanner(new FixedEnricher(special, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Tv, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items);
        Assert.Equal(MediaClass.Special, item.Class);
        Assert.Equal(Path.Combine(temp.Path, "Sample Show (2024)", "Specials", "Sample Show - S00E01 - Holiday Special.mkv"), item.DestinationPath);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
    }

    [Fact]
    public async Task StackedMoviePartsKeepDistinctPartNumbersInThePlan()
    {
        using var temp = new TempDirectory();
        var first = temp.Combine("Sample Movie (2020) - cd1.mkv");
        var second = temp.Combine("Sample Movie (2020) - cd2.mkv");
        await File.WriteAllTextAsync(first, "part one", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(second, "part two", TestContext.Current.CancellationToken);
        var enricher = new FixedEnricher(Record("Sample Movie", 2020, "42"), 100);
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        Assert.Equal(2, plan.Items.Count);
        Assert.All(enricher.Queries, query => Assert.False(query.CompareRuntime)); // a part plays shorter than the movie
        Assert.All(plan.Items, item => Assert.Equal(MediaClass.MultiPartMovie, item.Class));
        Assert.Equal(
            new[] { "Sample Movie (2020) - Part 01.mkv", "Sample Movie (2020) - Part 02.mkv" },
            plan.Items.Select(item => Path.GetFileName(item.DestinationPath!)).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.All(plan.Items, item => Assert.Equal(PlanItemStatus.Ready, item.Status));
        Assert.All(plan.Items, item => Assert.Empty(item.DuplicateCandidates)); // parts of one movie are not duplicates
    }

    [Fact]
    public async Task SidecarDestinationOccupiedByDirectoryBlocksTheWholePlan()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("movie_final_1080p.mkv");
        var subtitle = temp.Combine("movie_final_1080p.en.srt");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(subtitle, "subtitle", TestContext.Current.CancellationToken);
        var occupiedSidecarPath = temp.Combine("The Matrix (1999)", "The Matrix (1999) - 1080p.en.srt");
        Directory.CreateDirectory(occupiedSidecarPath);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        var item = Assert.Single(plan.Items, entry => entry.SourcePath == source);
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Empty(item.Steps);
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(subtitle));
        Assert.True(Directory.Exists(occupiedSidecarPath));
    }

    [Fact]
    public async Task InboxMovieIsPlannedIntoTheMoviesRootWithoutTouchingTheInbox()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var source = Path.Combine(inbox, "The.Matrix.1999.1080p.mkv");
        var subtitle = Path.Combine(inbox, "The.Matrix.1999.1080p.en.srt");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(subtitle, "subtitle", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(OrganizerRootKind.Movies, item.DestinationRootKind);
        Assert.Equal(Path.Combine(movies, "The Matrix (1999)", "The Matrix (1999) - 1080p.mkv"), item.DestinationPath);
        Assert.All(item.Steps, s => Assert.StartsWith(movies + Path.DirectorySeparatorChar, s.DestinationPath, StringComparison.Ordinal));
        Assert.Contains(item.Steps, s => s.SourcePath == subtitle);
        Assert.True(File.Exists(source));
        Assert.Empty(Directory.GetDirectories(movies));
    }

    [Fact]
    public async Task InboxEpisodeIsPlannedIntoTheTvRoot()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var tv = Directory.CreateDirectory(temp.Combine("tv")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Breaking.Bad.S01E02.mkv"), "video", TestContext.Current.CancellationToken);
        var episode = Record("Cat's in the Bag...", 2008, "1399") with { Kind = MediaKind.Episode };
        var planner = new OrganizationPlanner(new FixedEnricher(episode, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(tv: tv));

        var item = Assert.Single(plan.Items);
        Assert.Equal(OrganizerRootKind.Tv, item.DestinationRootKind);
        Assert.StartsWith(tv + Path.DirectorySeparatorChar, item.DestinationPath, StringComparison.Ordinal);
        Assert.Contains(Path.DirectorySeparatorChar + "Season 01" + Path.DirectorySeparatorChar, item.DestinationPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboxItemIsBlockedBeforeIdentificationWhenItsLibraryRootIsMissing()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "The.Matrix.1999.mkv"), "video", TestContext.Current.CancellationToken);
        var enricher = new FixedEnricher(Record("The Matrix", 1999, "603"), 100);
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(tv: temp.Combine("tv-missing")));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Blocked, item.Status);
        Assert.Null(item.DestinationPath);
        Assert.Empty(item.Steps);
        Assert.Empty(enricher.Queries);
    }

    [Fact]
    public async Task InboxThatOverlapsItsLibraryRootIsBlocked()
    {
        using var temp = new TempDirectory();
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var inbox = Directory.CreateDirectory(Path.Combine(movies, "incoming")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "The.Matrix.1999.mkv"), "video", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Blocked, item.Status);
        Assert.Contains("overlap", item.Reasons[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboxAnimeMovieIsPlannedIntoTheAnimeRoot()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var anime = Directory.CreateDirectory(temp.Combine("anime")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Spirited.Away.2001.1080p.mkv"), "video", TestContext.Current.CancellationToken);
        var record = Record("Spirited Away", 2001, "129") with { IsAnimation = true, OriginalLanguage = "ja" };
        var planner = new OrganizationPlanner(new FixedEnricher(record, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies, anime: anime));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(OrganizerRootKind.Anime, item.DestinationRootKind);
        Assert.True(item.IsAnime);
        Assert.Equal(Path.Combine(anime, "Spirited Away (2001)", "Spirited Away (2001) - 1080p.mkv"), item.DestinationPath);
        Assert.All(item.Steps, s => Assert.StartsWith(anime + Path.DirectorySeparatorChar, s.DestinationPath, StringComparison.Ordinal));
    }

    [Fact]
    public async Task InboxAnimeEpisodeIsPlannedIntoTheAnimeRoot()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var tv = Directory.CreateDirectory(temp.Combine("tv")).FullName;
        var anime = Directory.CreateDirectory(temp.Combine("anime")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Frieren.S01E02.mkv"), "video", TestContext.Current.CancellationToken);
        var record = Record("Frieren", 2023, "209867") with { Kind = MediaKind.Episode, IsAnimation = true, OriginalLanguage = "ja" };
        var planner = new OrganizationPlanner(new FixedEnricher(record, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(tv: tv, anime: anime));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(OrganizerRootKind.Anime, item.DestinationRootKind);
        Assert.StartsWith(anime + Path.DirectorySeparatorChar, item.DestinationPath, StringComparison.Ordinal);
        Assert.Contains(Path.DirectorySeparatorChar + "Season 01" + Path.DirectorySeparatorChar, item.DestinationPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboxEpisodeNamedByIdLooksUpItsSeriesOnlyWhenAnAnimeRootIsSet()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var tv = Directory.CreateDirectory(temp.Combine("tv")).FullName;
        var anime = Directory.CreateDirectory(temp.Combine("anime")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Frieren [tmdbid-209867] S01E02.mkv"), "video", TestContext.Current.CancellationToken);
        var record = Record("Frieren", 2023, "209867") with { Kind = MediaKind.Episode, IsAnimation = true, OriginalLanguage = "ja" };
        var withAnime = new FixedEnricher(record, 100);
        var withoutAnime = new FixedEnricher(record, 100);

        var animePlan = await new OrganizationPlanner(withAnime, new FakeConfigurationAccessor())
            .PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(tv: tv, anime: anime));
        var tvPlan = await new OrganizationPlanner(withoutAnime, new FakeConfigurationAccessor())
            .PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(tv: tv));

        Assert.Equal(OrganizerRootKind.Anime, Assert.Single(animePlan.Items).DestinationRootKind);
        Assert.Contains(withAnime.Queries, q => q.Kind == MediaKind.Series && q.Ids.Tmdb == "209867");
        Assert.Equal(OrganizerRootKind.Tv, Assert.Single(tvPlan.Items).DestinationRootKind);
        Assert.DoesNotContain(withoutAnime.Queries, q => q.Kind == MediaKind.Series);
    }

    [Theory]
    [InlineData(true, "en")]
    [InlineData(false, "ja")]
    public async Task InboxMovieThatIsNotJapaneseAnimationStaysInTheMoviesRoot(bool isAnimation, string language)
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var anime = Directory.CreateDirectory(temp.Combine("anime")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Some.Film.2010.mkv"), "video", TestContext.Current.CancellationToken);
        var record = Record("Some Film", 2010, "1") with { IsAnimation = isAnimation, OriginalLanguage = language };
        var planner = new OrganizationPlanner(new FixedEnricher(record, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies, anime: anime));

        var item = Assert.Single(plan.Items);
        Assert.Equal(OrganizerRootKind.Movies, item.DestinationRootKind);
        Assert.False(item.IsAnime);
    }

    [Fact]
    public async Task InboxAnimeGoesToTheMoviesRootWhenNoAnimeRootIsSet()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "Spirited.Away.2001.mkv"), "video", TestContext.Current.CancellationToken);
        var record = Record("Spirited Away", 2001, "129") with { IsAnimation = true, OriginalLanguage = "ja" };
        var planner = new OrganizationPlanner(new FixedEnricher(record, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies));

        var item = Assert.Single(plan.Items);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(OrganizerRootKind.Movies, item.DestinationRootKind);
    }

    [Fact]
    public async Task InboxAnimeIsBlockedWhenTheAnimeRootIsMissingOrOverlaps()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var source = Path.Combine(inbox, "Spirited.Away.2001.mkv");
        await File.WriteAllTextAsync(source, "video", TestContext.Current.CancellationToken);
        var record = Record("Spirited Away", 2001, "129") with { IsAnimation = true, OriginalLanguage = "ja" };
        var planner = new OrganizationPlanner(new FixedEnricher(record, 100), new FakeConfigurationAccessor());

        var missing = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies, anime: temp.Combine("anime-missing")));
        var overlapping = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies, anime: temp.Path));

        foreach (var item in new[] { Assert.Single(missing.Items), Assert.Single(overlapping.Items) })
        {
            Assert.Equal(PlanItemStatus.Blocked, item.Status);
            Assert.StartsWith("This is anime, and ", item.Reasons[0], StringComparison.Ordinal);
            Assert.Null(item.DestinationPath);
            Assert.Empty(item.Steps);
        }

        Assert.Contains("overlap", Assert.Single(overlapping.Items).Reasons[0], StringComparison.Ordinal);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task SameMovieInTheSameQualityTwice_IsADuplicateCandidate_AndNothingIsReady()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var mkv = Path.Combine(inbox, "The.Matrix.1999.1080p.mkv");
        var mp4 = Path.Combine(inbox, "the matrix (1999) 1080P.mp4");
        await File.WriteAllTextAsync(mkv, "one", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(mp4, "two", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies));

        Assert.Equal(2, plan.Items.Count);
        var first = Assert.Single(plan.Items, i => i.SourcePath == mkv);
        var second = Assert.Single(plan.Items, i => i.SourcePath == mp4);
        Assert.Equal([mp4], first.DuplicateCandidates);
        Assert.Equal([mkv], second.DuplicateCandidates);
        Assert.Equal(first.DuplicateKey, second.DuplicateKey);
        Assert.All(plan.Items, item =>
        {
            Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
            Assert.Empty(item.Collisions); // different file types plan to different names
            Assert.NotEmpty(item.Steps); // a person can still approve the one to keep
            Assert.Contains(item.Reasons, r => r.Contains("same movie in the same version", StringComparison.Ordinal));
        });
        Assert.True(File.Exists(mkv));
        Assert.True(File.Exists(mp4));
    }

    [Fact]
    public async Task SameMovieInDifferentQualities_IsNotADuplicate()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.1080p.mkv"), "one", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.2160p.mkv"), "two", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        Assert.Equal(2, plan.Items.Count);
        Assert.NotEqual(plan.Items[0].DuplicateKey, plan.Items[1].DuplicateKey);
        Assert.All(plan.Items, item =>
        {
            Assert.Equal(PlanItemStatus.Ready, item.Status);
            Assert.Empty(item.DuplicateCandidates);
        });
    }

    [Fact]
    public async Task MatchBelowHighConfidence_IsNeverCalledADuplicate()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.1080p.mkv"), "one", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.1080p.mp4"), "two", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), ConfidenceScore.HighThreshold - 1), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Movies, 100, 50, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        Assert.All(plan.Items, item =>
        {
            Assert.Null(item.DuplicateKey);
            Assert.Empty(item.DuplicateCandidates);
            Assert.Equal(PlanItemStatus.Ready, item.Status);
        });
    }

    [Fact]
    public async Task SameEpisodeTwice_IsADuplicateCandidate()
    {
        using var temp = new TempDirectory();
        var first = temp.Combine("Breaking.Bad.S01E02.mkv");
        var second = temp.Combine("Breaking Bad - 1x02.avi");
        await File.WriteAllTextAsync(first, "one", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(second, "two", TestContext.Current.CancellationToken);
        var episode = Record("Cat's in the Bag...", 2008, "1399") with { Kind = MediaKind.Episode };
        var planner = new OrganizationPlanner(new FixedEnricher(episode, 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(temp.Path, OrganizerRootKind.Tv, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken);

        Assert.Equal([second], Assert.Single(plan.Items, i => i.SourcePath == first).DuplicateCandidates);
        Assert.All(plan.Items, item =>
        {
            Assert.StartsWith("episode:tmdb:1399:1:2|", item.DuplicateKey, StringComparison.Ordinal);
            Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
            Assert.Contains(item.Reasons, r => r.Contains("same episode", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task VideoWithTheSameNameAndAnotherTypeAtTheDestination_IsADuplicateCandidate()
    {
        using var temp = new TempDirectory();
        var inbox = Directory.CreateDirectory(temp.Combine("inbox")).FullName;
        var movies = Directory.CreateDirectory(temp.Combine("movies")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(movies, "The Matrix (1999)")).FullName;
        var existing = Path.Combine(folder, "The Matrix (1999) - 1080p.mp4");
        var poster = Path.Combine(folder, "The Matrix (1999) - 1080p.jpg");
        await File.WriteAllTextAsync(existing, "already here", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(poster, "image", TestContext.Current.CancellationToken);
        var source = Path.Combine(inbox, "The.Matrix.1999.1080p.mkv");
        await File.WriteAllTextAsync(source, "new", TestContext.Current.CancellationToken);
        var planner = new OrganizationPlanner(new FixedEnricher(Record("The Matrix", 1999, "603"), 100), new FakeConfigurationAccessor());

        var plan = await planner.PlanAsync(inbox, OrganizerRootKind.Inbox, 100, 95, NamingTemplateSet.Default, TestContext.Current.CancellationToken, LibraryRoots(movies: movies));

        var item = Assert.Single(plan.Items);
        Assert.Equal([existing], item.DuplicateCandidates); // the image with the same name is not a video
        Assert.Equal(PlanItemStatus.RequiresReview, item.Status);
        Assert.Contains(item.Reasons, r => r.Contains("same name and another file type", StringComparison.Ordinal));
        Assert.Equal("already here", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(source));
    }

    private static Dictionary<OrganizerRootKind, string> LibraryRoots(string movies = "", string tv = "", string anime = "")
        => new() { [OrganizerRootKind.Movies] = movies, [OrganizerRootKind.Tv] = tv, [OrganizerRootKind.Anime] = anime };

    private static ProviderRecord Record(string title, int year, string tmdbId)
        => new()
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Title = title,
            PremiereDate = new DateOnly(year, 1, 1),
            Ids = new ExternalIds { Tmdb = tmdbId },
        };

    private sealed class FixedEnricher(ProviderRecord record, int confidence, bool rejectSeasonlessEpisodes = false) : IMetadataEnricher
    {
        public EpisodeAddress? FoundByDate { get; init; }

        public MediaQuery? LastQuery { get; private set; }

        public List<MediaQuery> Queries { get; } = [];

        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
        {
            LastQuery = query;
            Queries.Add(query);
            if (rejectSeasonlessEpisodes && query.Kind == MediaKind.Episode && query.SeasonNumber is null && query.AirDate is null)
            {
                return Task.FromResult<EnrichmentResult?>(null);
            }

            return Task.FromResult<EnrichmentResult?>(new EnrichmentResult
            {
                SubjectKey = "movie:tmdb:" + record.Ids.Tmdb,
                Confidence = new ConfidenceScore(confidence),
                IdentifiedById = true,
                EpisodeFoundByDate = query.Kind == MediaKind.Episode ? FoundByDate : null,
                Metadata = new MergedMetadata(record, []),
                Ratings = [],
                UnifiedScore = new UnifiedScoreResult(null, [], 0),
            });
        }

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ScoredCandidate>>([]);

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ArtworkCandidate>>([]);
    }

    private sealed class UnreachableEnricher : IMetadataEnricher
    {
        public int Calls { get; private set; }

        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            throw new ProviderUnavailableException("Tmdb is unavailable: connection failed.");
        }

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ScoredCandidate>>([]);

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ArtworkCandidate>>([]);
    }
}
