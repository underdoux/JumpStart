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
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Ratings;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer;

public sealed class ManualMatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ChosenMatch_MakesALowConfidenceMovieReady_WithoutTouchingFiles()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["603"] = Movie("The Matrix", 1999, "603");
        var planner = new OrganizationPlanner(enricher, Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);
        Assert.Empty(Assert.Single(plan.Items).Steps);

        var updated = await planner.PlanWithChosenMatchAsync(plan, source, "603", Ct);

        var item = Assert.Single(updated.Items);
        Assert.Equal(plan.Id, updated.Id);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal(100, item.Confidence);
        Assert.Equal(Path.Combine(temp.Path, "The Matrix (1999)", "The Matrix (1999).mkv"), item.DestinationPath);
        Assert.StartsWith("You chose this match: TMDB movie 603.", item.Reasons[0], StringComparison.Ordinal);
        Assert.NotEmpty(item.Steps);
        Assert.Equal("603", enricher.Enriched.Last().Ids.Tmdb);
        Assert.True(File.Exists(source));
        Assert.Single(Directory.GetFiles(temp.Path));
        Assert.Empty(Directory.GetDirectories(temp.Path));
    }

    [Fact]
    public async Task ChosenMatch_ForAnEpisode_UsesTheSeriesId()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("Some.Show.S01E02.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["1399"] = Movie("Some Show", 2011, "1399") with { Kind = MediaKind.Series };
        var planner = new OrganizationPlanner(enricher, Settings(tv: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Tv, Ct);
        Assert.Equal(PlanItemStatus.RequiresReview, Assert.Single(plan.Items).Status);

        var updated = await planner.PlanWithChosenMatchAsync(plan, source, "1399", Ct);

        var item = Assert.Single(updated.Items);
        Assert.Equal(PlanItemStatus.Ready, item.Status);
        Assert.Equal("1399", enricher.Enriched.Last().SeriesIds.Tmdb);
        Assert.Equal(MediaKind.Series, enricher.Searched.Last().Kind);
        Assert.Contains("TMDB series 1399", item.Reasons[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChosenMatch_TmdbDoesNotKnowTheId_IsRefused()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var planner = new OrganizationPlanner(new MatchEnricher(), Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanWithChosenMatchAsync(plan, source, "999", Ct));

        Assert.Contains("TMDB has no movie with ID 999", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("0")]
    public async Task ChosenMatch_IdThatIsNotANumber_IsRefused(string id)
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var planner = new OrganizationPlanner(new MatchEnricher(), Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => planner.PlanWithChosenMatchAsync(plan, source, id, Ct));
    }

    [Fact]
    public async Task ChosenMatch_FileOfUnknownKind_IsRefused()
    {
        var planner = new OrganizationPlanner(new MatchEnricher(), Settings());
        var plan = new OrganizationPlan
        {
            Id = Guid.NewGuid(),
            RootKind = OrganizerRootKind.Movies,
            RootPath = "/media/movies",
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [new PlanItem { SourcePath = "/media/movies/clip.mkv", Class = MediaClass.Unknown, Status = PlanItemStatus.RequiresReview }],
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanWithChosenMatchAsync(plan, "/media/movies/clip.mkv", "603", Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => planner.SearchMatchesAsync(plan, "/media/movies/clip.mkv", null, null, Ct));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => planner.PlanWithChosenMatchAsync(plan, "/media/movies/other.mkv", "603", Ct));
    }

    [Fact]
    public async Task ChosenMatch_KeepsDestinationsOfTheOtherItems()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(temp.Combine("The.Matrix.1999.mkv"), "video", Ct);
        var other = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(other, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["603"] = Movie("The Matrix", 1999, "603");
        enricher.ByTitle["The Matrix"] = Movie("The Matrix", 1999, "603");
        var planner = new OrganizationPlanner(enricher, Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);

        var updated = await planner.PlanWithChosenMatchAsync(plan, other, "603", Ct);

        var item = updated.Items.Single(i => i.SourcePath == other);
        Assert.Contains(item.Collisions, c => c.Kind == CollisionKind.PlanConflict);
        Assert.Empty(item.Steps);
        Assert.NotEmpty(updated.Items.Single(i => i.SourcePath != other).Steps);
    }

    [Fact]
    public async Task ChosenMatch_MarksADuplicateOnBothItems()
    {
        using var temp = new TempDirectory();
        var first = temp.Combine("The.Matrix.1999.1080p.mkv");
        await File.WriteAllTextAsync(first, "video", Ct);
        var second = temp.Combine("quiet.harbor.2020.1080p.mp4");
        await File.WriteAllTextAsync(second, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["603"] = Movie("The Matrix", 1999, "603");
        enricher.ByTitle["The Matrix"] = Movie("The Matrix", 1999, "603");
        var planner = new OrganizationPlanner(enricher, Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);
        Assert.Equal(PlanItemStatus.Ready, plan.Items.Single(i => i.SourcePath == first).Status);

        var updated = await planner.PlanWithChosenMatchAsync(plan, second, "603", Ct);

        var a = updated.Items.Single(i => i.SourcePath == first);
        var b = updated.Items.Single(i => i.SourcePath == second);
        Assert.Equal(PlanItemStatus.RequiresReview, a.Status);
        Assert.Equal(PlanItemStatus.RequiresReview, b.Status);
        Assert.Equal([second], a.DuplicateCandidates);
        Assert.Equal([first], b.DuplicateCandidates);

        // Choosing the same match again does not repeat the warning on the other item.
        var again = await planner.PlanWithChosenMatchAsync(updated, second, "603", Ct);
        Assert.Single(again.Items.Single(i => i.SourcePath == first).Reasons, r => r.Contains("same movie", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChosenMatch_AfterTheFoldersChanged_IsRefused()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["603"] = Movie("The Matrix", 1999, "603");
        var configuration = new PluginConfiguration { MoviesRootPath = temp.Path };
        var planner = new OrganizationPlanner(enricher, new FakeConfigurationAccessor(configuration));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);
        configuration.MoviesRootPath = temp.Combine("elsewhere");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanWithChosenMatchAsync(plan, source, "603", Ct));

        Assert.Contains("folders changed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChosenMatch_FileGone_IsRefused()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var enricher = new MatchEnricher();
        enricher.Known["603"] = Movie("The Matrix", 1999, "603");
        var planner = new OrganizationPlanner(enricher, Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);
        File.Delete(source);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanWithChosenMatchAsync(plan, source, "603", Ct));

        Assert.Contains("no longer where", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchMatches_UsesTheFileNameUnlessATitleIsTyped()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("quiet.harbor.2020.mkv");
        await File.WriteAllTextAsync(source, "video", Ct);
        var enricher = new MatchEnricher();
        var planner = new OrganizationPlanner(enricher, Settings(movies: temp.Path));
        var plan = await planner.PlanConfiguredRootAsync(OrganizerRootKind.Movies, Ct);

        await planner.SearchMatchesAsync(plan, source, null, null, Ct);
        var fromName = enricher.Searched.Last();
        await planner.SearchMatchesAsync(plan, source, "  The Matrix ", null, Ct);
        var typed = enricher.Searched.Last();

        Assert.Equal(MediaKind.Movie, fromName.Kind);
        Assert.Equal("quiet harbor", fromName.Title, ignoreCase: true);
        Assert.Equal(2020, fromName.Year);
        Assert.Equal("The Matrix", typed.Title);
        Assert.Null(typed.Year);
    }

    private static FakeConfigurationAccessor Settings(string movies = "", string tv = "")
        => new(new PluginConfiguration { MoviesRootPath = movies, TvRootPath = tv });

    private static ProviderRecord Movie(string title, int year, string tmdbId)
        => new()
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Title = title,
            PremiereDate = new DateOnly(year, 1, 1),
            Ids = new ExternalIds { Tmdb = tmdbId },
        };

    /// <summary>Knows some TMDB IDs; a title search finds a weak match unless the title is listed.</summary>
    private sealed class MatchEnricher : IMetadataEnricher
    {
        public Dictionary<string, ProviderRecord> Known { get; } = [];

        public Dictionary<string, ProviderRecord> ByTitle { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<MediaQuery> Enriched { get; } = [];

        public List<MediaQuery> Searched { get; } = [];

        public Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken)
        {
            Enriched.Add(query);
            var id = query.Kind == MediaKind.Episode ? query.SeriesIds.Tmdb : query.Ids.Tmdb;
            if (id is not null && Known.TryGetValue(id, out var known))
            {
                var record = query.Kind == MediaKind.Episode ? known with { Kind = MediaKind.Episode, Title = "Episode Two" } : known;
                return Task.FromResult<EnrichmentResult?>(Result(record, 100));
            }

            if (query.Title is not null && ByTitle.TryGetValue(query.Title, out var byTitle))
            {
                return Task.FromResult<EnrichmentResult?>(Result(byTitle, 100));
            }

            // A weak match: below the threshold, or no series at all for an episode.
            return Task.FromResult(query.Kind == MediaKind.Series ? null : Result(Movie("Wrong Film", 2020, "1"), 60));
        }

        public Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken)
        {
            Searched.Add(query);
            if (query.Ids.Tmdb is string id)
            {
                return Task.FromResult<IReadOnlyList<ScoredCandidate>>(Known.TryGetValue(id, out var record)
                    ? [new ScoredCandidate(new MatchCandidate(MetadataSource.Tmdb, id, record.Title!), new ConfidenceScore(100), [])]
                    : []);
            }

            return Task.FromResult<IReadOnlyList<ScoredCandidate>>([]);
        }

        public Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ArtworkCandidate>>([]);

        private static EnrichmentResult Result(ProviderRecord record, int confidence)
            => new()
            {
                SubjectKey = "movie:tmdb:" + record.Ids.Tmdb,
                Confidence = new ConfidenceScore(confidence),
                IdentifiedById = confidence == 100,
                Metadata = new MergedMetadata(record, []),
                Ratings = [],
                UnifiedScore = new UnifiedScoreResult(null, [], 0),
            };
    }
}
