using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.FileOperations;

/// <summary>Execution of inbox items, which move out of the inbox root into a library root.</summary>
public sealed class InboxToLibraryExecutionTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly string _inbox;
    private readonly string _movies;
    private readonly string _source;
    private readonly string _destination;
    private JumpStartDatabase? _database;
    private SafeFileOperationService? _service;

    public InboxToLibraryExecutionTests()
    {
        _inbox = _temp.Combine("inbox");
        _movies = _temp.Combine("movies");
        Directory.CreateDirectory(_inbox);
        Directory.CreateDirectory(_movies);
        _source = Path.Combine(_inbox, "Arrival.2016.1080p.mkv");
        _destination = Path.Combine(_movies, "Arrival (2016)", "Arrival (2016).mkv");
        File.WriteAllText(_source, "video");
    }

    public void Dispose()
    {
        _service?.Dispose();
        _database?.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task InboxItemMovesIntoTheMoviesRootAndJournalsBothRoots()
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var item = InboxItem(OrganizerRootKind.Movies);

        var result = await service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None);

        Assert.Equal(OperationState.Completed, result.State);
        Assert.False(File.Exists(_source));
        Assert.Equal("video", await File.ReadAllTextAsync(_destination, CancellationToken.None));
        var operation = await journal.GetAsync(result.OperationId, CancellationToken.None);
        Assert.NotNull(operation);
        Assert.Equal(PathValidator.Canonicalize(_inbox), operation.RootPath);
        Assert.Equal(PathValidator.Canonicalize(_movies), operation.DestinationRootPath);
        var entry = Assert.Single(await journal.GetHistoryAsync(new OperationHistoryQuery(), CancellationToken.None));
        Assert.Equal(PathValidator.Canonicalize(_movies), entry.DestinationRootPath);
        Assert.Equal(PathValidator.Canonicalize(_destination), entry.PrimaryDestinationPath);
    }

    [Fact]
    public async Task RollbackReturnsTheFileToTheInbox()
    {
        var (service, _) = await CreateServiceAsync(Settings());
        var item = InboxItem(OrganizerRootKind.Movies);
        var executed = await service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None);

        var result = await service.RollbackCompletedOperationAsync(executed.OperationId, CancellationToken.None);

        Assert.Equal(OperationState.RolledBack, result.State);
        Assert.Equal("video", await File.ReadAllTextAsync(_source, CancellationToken.None));
        Assert.False(Directory.Exists(Path.GetDirectoryName(_destination)));
    }

    [Fact]
    public async Task RollbackIsRefusedOnceTheDestinationRootIsNoLongerConfigured()
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var item = InboxItem(OrganizerRootKind.Movies);
        var executed = await service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None);
        using var changed = new SafeFileOperationService(
            journal,
            new FakeConfigurationAccessor(new PluginConfiguration { InboxRootPath = _inbox, DryRun = false }),
            new NoOpFileOperationGateway());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => changed.RollbackCompletedOperationAsync(executed.OperationId, CancellationToken.None));
        Assert.True(File.Exists(_destination));
        Assert.False(File.Exists(_source));
    }

    [Fact]
    public async Task InterruptedInboxOperationNeedsAttentionWhenTheDestinationRootIsGone()
    {
        var (_, journal) = await CreateServiceAsync(Settings());
        var operationId = Guid.NewGuid();
        await journal.BeginAsync(
            operationId,
            new OperationRoots(PathValidator.Canonicalize(_inbox)!, PathValidator.Canonicalize(_movies)!),
            InboxItem(OrganizerRootKind.Movies).Steps,
            CancellationToken.None);
        using var changed = new SafeFileOperationService(
            journal,
            new FakeConfigurationAccessor(new PluginConfiguration { InboxRootPath = _inbox, DryRun = false }),
            new NoOpFileOperationGateway());

        await changed.ReconcileInterruptedOperationAsync(operationId, CancellationToken.None);

        var operation = await journal.GetAsync(operationId, CancellationToken.None);
        Assert.Equal(OperationState.NeedsAttention, operation!.State);
        Assert.True(File.Exists(_source));
    }

    [Fact]
    public async Task SameRootOperationJournalsNoDestinationRoot()
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var source = Path.Combine(_movies, "Arrival_final.mkv");
        File.WriteAllText(source, "video");
        var item = Item(source, _destination, destinationRootKind: null);
        var plan = Plan(OrganizerRootKind.Movies, _movies, item);

        var result = await service.ExecuteAsync(plan, item, approved: true, CancellationToken.None);

        Assert.Equal(OperationState.Completed, result.State);
        var operation = await journal.GetAsync(result.OperationId, CancellationToken.None);
        Assert.Null(operation!.DestinationRootPath);
        Assert.Equal(operation.RootPath, operation.Roots.Destination);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OrganizerRootKind.Inbox)]
    public async Task InboxItemWithoutALibraryDestinationIsRefused(OrganizerRootKind? destinationRootKind)
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var item = InboxItem(destinationRootKind);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None));
        await AssertUntouchedAsync(journal);
    }

    [Fact]
    public async Task LibraryItemMayNotMoveIntoAnotherRoot()
    {
        var tv = _temp.Combine("tv");
        Directory.CreateDirectory(tv);
        var (service, journal) = await CreateServiceAsync(Settings(tv: tv));
        var source = Path.Combine(_movies, "Arrival_final.mkv");
        File.WriteAllText(source, "video");
        var item = Item(source, Path.Combine(tv, "Arrival", "Arrival.mkv"), OrganizerRootKind.Tv);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(Plan(OrganizerRootKind.Movies, _movies, item), item, approved: true, CancellationToken.None));
        Assert.True(File.Exists(source));
        Assert.Empty(await journal.GetHistoryAsync(new OperationHistoryQuery(), CancellationToken.None));
    }

    [Fact]
    public async Task InboxItemIsRefusedWhenItsLibraryRootIsNotConfigured()
    {
        var (service, journal) = await CreateServiceAsync(Settings(movies: string.Empty));
        var item = InboxItem(OrganizerRootKind.Movies);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None));
        await AssertUntouchedAsync(journal);
    }

    [Fact]
    public async Task InboxItemIsRefusedWhenTheRootsOverlap()
    {
        var nestedMovies = Path.Combine(_inbox, "movies");
        Directory.CreateDirectory(nestedMovies);
        var (service, journal) = await CreateServiceAsync(Settings(movies: nestedMovies));
        var item = Item(_source, Path.Combine(nestedMovies, "Arrival (2016)", "Arrival (2016).mkv"), OrganizerRootKind.Movies);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None));
        await AssertUntouchedAsync(journal);
    }

    [Fact]
    public async Task InboxStepThatWritesBackIntoTheInboxIsRefused()
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var item = Item(_source, Path.Combine(_inbox, "Arrival (2016)", "Arrival (2016).mkv"), OrganizerRootKind.Movies);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None));
        await AssertUntouchedAsync(journal);
    }

    [Fact]
    public async Task InboxStepWhoseSourceIsOutsideTheInboxIsRefused()
    {
        var (service, journal) = await CreateServiceAsync(Settings());
        var stray = Path.Combine(_movies, "Stray.mkv");
        File.WriteAllText(stray, "other");
        var item = Item(stray, _destination, OrganizerRootKind.Movies);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ExecuteAsync(InboxPlan(item), item, approved: true, CancellationToken.None));
        Assert.True(File.Exists(stray));
        Assert.False(File.Exists(_destination));
        Assert.Empty(await journal.GetHistoryAsync(new OperationHistoryQuery(), CancellationToken.None));
    }

    private static PlanItem Item(string source, string destination, OrganizerRootKind? destinationRootKind)
        => new()
        {
            SourcePath = source,
            DestinationPath = destination,
            Class = MediaClass.Movie,
            Status = PlanItemStatus.Ready,
            DestinationRootKind = destinationRootKind,
            Steps =
            [
                new PlanStep(PlanStepKind.CreateDirectory, null, Path.GetDirectoryName(destination)!),
                new PlanStep(PlanStepKind.MoveFile, source, destination),
            ],
        };

    private static OrganizationPlan Plan(OrganizerRootKind rootKind, string root, PlanItem item)
        => new()
        {
            Id = Guid.NewGuid(),
            RootKind = rootKind,
            RootPath = root,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [item],
        };

    private PlanItem InboxItem(OrganizerRootKind? destinationRootKind)
        => Item(_source, _destination, destinationRootKind);

    private OrganizationPlan InboxPlan(PlanItem item)
        => Plan(OrganizerRootKind.Inbox, _inbox, item);

    private PluginConfiguration Settings(string? movies = null, string? tv = null)
        => new() { InboxRootPath = _inbox, MoviesRootPath = movies ?? _movies, TvRootPath = tv ?? string.Empty, DryRun = false };

    private async Task AssertUntouchedAsync(SqliteOperationJournal journal)
    {
        Assert.Equal("video", await File.ReadAllTextAsync(_source, CancellationToken.None));
        Assert.False(File.Exists(_destination));
        Assert.Empty(await journal.GetHistoryAsync(new OperationHistoryQuery(), CancellationToken.None));
    }

    private async Task<(SafeFileOperationService Service, SqliteOperationJournal Journal)> CreateServiceAsync(PluginConfiguration settings)
    {
        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await _database.InitializeAsync(CancellationToken.None);
        var journal = new SqliteOperationJournal(_database, TimeProvider.System);
        _service = new SafeFileOperationService(journal, new FakeConfigurationAccessor(settings), new NoOpFileOperationGateway());
        return (_service, journal);
    }
}
