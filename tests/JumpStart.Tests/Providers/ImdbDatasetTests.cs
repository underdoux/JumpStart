using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.BackgroundJobs;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using JumpStart.Providers.ImdbDataset;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class ImdbDatasetTests : IDisposable
{
    private const string Header = "tconst\taverageRating\tnumVotes";

    private readonly TempDirectory _temp = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero));
    private readonly FakeConfigurationAccessor _configuration = new();
    private readonly FakeHttpHandler _handler = new();
    private readonly ProviderHealthMonitor _health;
    private readonly JumpStartDatabase _database;
    private readonly SqliteImdbRatingStore _store;

    public ImdbDatasetTests()
    {
        _health = new ProviderHealthMonitor(_clock);
        _database = new JumpStartDatabase(_temp.Combine("jumpstart.db"), SchemaMigrations.All, new CapturingLogger<JumpStartDatabase>(), _clock);
        _store = new SqliteImdbRatingStore(_database, new CapturingLogger<SqliteImdbRatingStore>());
    }

    public void Dispose()
    {
        _store.Dispose();
        _database.Dispose();
        _temp.Dispose();
    }

    [Theory]
    [InlineData("tt0133093\t8.7\t2100000", true)]
    [InlineData("tt0000001\t5.7\t0", true)]
    [InlineData("tt0133093\t8,7\t2100000", false)]
    [InlineData("tt0133093\t11\t5", false)]
    [InlineData("tt0133093\t-1\t5", false)]
    [InlineData("tt0133093\tNaN\t5", false)]
    [InlineData("tt0133093\t8.7\t-5", false)]
    [InlineData("nm0000206\t8.7\t5", false)]
    [InlineData("tt0133093\t8.7", false)]
    [InlineData("tt0133093\t8.7\t5\textra", false)]
    public void TryParse_AcceptsOnlyWellFormedRows(string line, bool valid)
    {
        Assert.Equal(valid, ImdbRatingsReader.TryParse(line, out var row));
        if (valid)
        {
            Assert.Equal(line.Split('\t')[0], row.TitleId);
        }
    }

    [Fact]
    public void Reader_ReadsRowsAndSkipsAFewBadLines()
    {
        var reader = new ImdbRatingsReader(minimumRows: 2);
        var lines = new List<string> { Header, "tt0133093\t8.7\t2100000", "garbage", string.Empty };
        lines.AddRange(TitleLines(200));
        using var file = Gzip([.. lines]);

        var rows = reader.Read(file).ToList();

        Assert.Equal(201, rows.Count);
        Assert.Equal(new ImdbRatingRow("tt0133093", 8.7, 2_100_000), rows[0]);
        Assert.Equal(1, reader.SkippedRows);
    }

    [Fact]
    public void Reader_WindowsLineEndingsAreAccepted()
    {
        var reader = new ImdbRatingsReader(minimumRows: 1);
        using var file = GzipRaw(Header + "\r\ntt0133093\t8.7\t2100000\r\n");

        Assert.Single(reader.Read(file));
    }

    [Fact]
    public void Reader_UnexpectedHeader_Throws()
    {
        var reader = new ImdbRatingsReader(minimumRows: 1);
        using var file = Gzip("tconst\ttitleType\tprimaryTitle", "tt0133093\tmovie\tThe Matrix");

        Assert.Throws<InvalidDataException>(() => reader.Read(file).ToList());
    }

    [Fact]
    public void Reader_TooFewRows_ThrowsAfterTheLastRow()
    {
        var reader = new ImdbRatingsReader(minimumRows: 3);
        using var file = Gzip(Header, "tt0133093\t8.7\t2100000", "tt0111161\t9.3\t3000000");

        var ex = Assert.Throws<InvalidDataException>(() => reader.Read(file).ToList());
        Assert.Contains("only 2 titles", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_TooManyBadLines_Throws()
    {
        var reader = new ImdbRatingsReader(minimumRows: 1);
        var lines = new List<string> { Header };
        lines.AddRange(TitleLines(20));
        lines.AddRange(Enumerable.Repeat("broken", 1));
        using var file = Gzip([.. lines]);

        Assert.Throws<InvalidDataException>(() => reader.Read(file).ToList());
    }

    [Fact]
    public void Reader_NotGzip_Throws()
    {
        var reader = new ImdbRatingsReader(minimumRows: 1);
        using var file = new MemoryStream(Encoding.UTF8.GetBytes(Header + "\ntt0133093\t8.7\t5\n"));

        Assert.Throws<InvalidDataException>(() => reader.Read(file).ToList());
    }

    [Fact]
    public async Task Store_ReplacesAllRatings_AndKeepsThemWhenAnImportFails()
    {
        await _database.InitializeAsync(CancellationToken.None);
        Assert.Null(await _store.GetStateAsync(CancellationToken.None));
        Assert.Null(await _store.FindAsync("tt0133093", CancellationToken.None));

        await _store.ReplaceAllAsync([new("tt0133093", 8.7, 2_100_000), new("tt0111161", 9.3, 3_000_000)], _clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(new ImdbRatingRow("tt0133093", 8.7, 2_100_000), await _store.FindAsync("tt0133093", CancellationToken.None));

        _clock.Advance(TimeSpan.FromDays(1));
        await _store.ReplaceAllAsync([new("tt0133093", 8.8, 2_200_000)], _clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(8.8, (await _store.FindAsync("tt0133093", CancellationToken.None))!.Value.Rating);
        Assert.Null(await _store.FindAsync("tt0111161", CancellationToken.None));
        var state = await _store.GetStateAsync(CancellationToken.None);
        Assert.Equal((_clock.GetUtcNow(), 1L), (state!.ImportedAt, state.TitleCount));

        await Assert.ThrowsAsync<InvalidDataException>(() => _store.ReplaceAllAsync(Failing(), _clock.GetUtcNow().AddDays(1), CancellationToken.None));
        Assert.Equal(8.8, (await _store.FindAsync("tt0133093", CancellationToken.None))!.Value.Rating);
        Assert.Equal(state, await _store.GetStateAsync(CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ReplaceAllAsync([], _clock.GetUtcNow().AddDays(1), CancellationToken.None));
        Assert.Equal(state, await _store.GetStateAsync(CancellationToken.None));

        static IEnumerable<ImdbRatingRow> Failing()
        {
            yield return new ImdbRatingRow("tt0133093", 1.0, 1);
            throw new InvalidDataException("damaged");
        }
    }

    [Fact]
    public async Task Store_BeforeTheMigration_ReturnsNothing()
    {
        Assert.Null(await _store.FindAsync("tt0133093", CancellationToken.None));
        Assert.Null(await _store.GetStateAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Import_WhenTurnedOff_DoesNotDownload()
    {
        await _database.InitializeAsync(CancellationToken.None);

        var result = await Importer().ImportAsync(force: true, CancellationToken.None);

        Assert.Equal(ImdbImportStatus.Disabled, result.Status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Import_DownloadsAndStores_ThenSkipsWhileFresh()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        ServeFile(Header, "tt0133093\t8.7\t2100000", "tt0111161\t9.3\t3000000");
        var importer = Importer();

        var first = await importer.ImportAsync(force: false, CancellationToken.None);

        Assert.Equal(ImdbImportStatus.Imported, first.Status);
        Assert.Equal(2, first.State!.TitleCount);
        Assert.Equal("https://datasets.imdbws.com/title.ratings.tsv.gz", Assert.Single(_handler.RequestUris));
        Assert.NotNull(_health.Snapshot().Single(h => h.Source == MetadataSource.ImdbDataset).LastSuccess);

        _clock.Advance(TimeSpan.FromHours(19));
        Assert.Equal(ImdbImportStatus.UpToDate, (await importer.ImportAsync(force: false, CancellationToken.None)).Status);
        Assert.Single(_handler.Requests);

        Assert.Equal(ImdbImportStatus.Imported, (await importer.ImportAsync(force: true, CancellationToken.None)).Status);
        Assert.Equal(2, _handler.Requests.Count);

        _clock.Advance(TimeSpan.FromHours(21));
        Assert.Equal(ImdbImportStatus.Imported, (await importer.ImportAsync(force: false, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Import_ServerErrorOrDamagedFile_KeepsTheStoredRatings()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        await _store.ReplaceAllAsync([new("tt0133093", 8.7, 2_100_000)], _clock.GetUtcNow().AddDays(-2), CancellationToken.None);

        _handler.On(_ => true, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var failed = await Importer().ImportAsync(force: false, CancellationToken.None);

        Assert.Equal(ImdbImportStatus.Failed, failed.Status);
        Assert.Contains("HTTP 503", failed.Message, StringComparison.Ordinal);
        Assert.Contains("still used", failed.Message, StringComparison.Ordinal);
        Assert.Equal(8.7, (await _store.FindAsync("tt0133093", CancellationToken.None))!.Value.Rating);
        Assert.Contains("HTTP 503", _health.Snapshot().Single(h => h.Source == MetadataSource.ImdbDataset).LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_DamagedFile_KeepsTheStoredRatings()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        await _store.ReplaceAllAsync([new("tt0133093", 8.7, 2_100_000)], _clock.GetUtcNow().AddDays(-2), CancellationToken.None);
        _handler.On(_ => true, _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("<html>not the file</html>")) });

        var failed = await Importer().ImportAsync(force: false, CancellationToken.None);

        Assert.Equal(ImdbImportStatus.Failed, failed.Status);
        Assert.Equal(8.7, (await _store.FindAsync("tt0133093", CancellationToken.None))!.Value.Rating);
    }

    [Fact]
    public async Task Import_Unreachable_FailsWithAPlainMessage()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        _handler.On(_ => true, _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no dns"));

        var failed = await Importer().ImportAsync(force: false, CancellationToken.None);

        Assert.Equal(ImdbImportStatus.Failed, failed.Status);
        Assert.Contains("could not be reached", failed.Message, StringComparison.Ordinal);
        Assert.Null(failed.State);
    }

    [Fact]
    public async Task RatingAdapter_ReadsTheStoredFile()
    {
        await _database.InitializeAsync(CancellationToken.None);
        await _store.ReplaceAllAsync([new("tt0133093", 8.7, 2_100_000)], _clock.GetUtcNow(), CancellationToken.None);
        var adapter = new ImdbDatasetRatingAdapter(_store, _configuration);

        Assert.False(adapter.IsConfigured);
        _configuration.Current.EnableImdbDataset = true;
        Assert.True(adapter.IsConfigured);

        var rating = Assert.Single(await adapter.GetRatingsAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt0133093" }, CancellationToken.None));
        Assert.Equal((RatingSource.Imdb, MetadataSource.ImdbDataset, 8.7, 2_100_000L), (rating.Source, rating.Provider, rating.Score, rating.Votes!.Value));
        Assert.Equal("https://www.imdb.com/title/tt0133093/", rating.Url!.AbsoluteUri);

        Assert.Empty(await adapter.GetRatingsAsync(MediaKind.Season, new ExternalIds { Imdb = "tt0133093" }, CancellationToken.None));
        Assert.Empty(await adapter.GetRatingsAsync(MediaKind.Movie, new ExternalIds { Imdb = "tt9999999" }, CancellationToken.None));
        Assert.Empty(await adapter.GetRatingsAsync(MediaKind.Movie, ExternalIds.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task Controller_ImportWhileTurnedOff_IsAConflict()
    {
        await _database.InitializeAsync(CancellationToken.None);
        var controller = new ImdbDatasetController(Importer(), _store, _configuration, _health);

        var conflict = Assert.IsType<ConflictObjectResult>((await controller.Import(CancellationToken.None)).Result);
        Assert.Contains("turned off", Assert.IsType<ProblemDetails>(conflict.Value).Detail, StringComparison.Ordinal);

        var state = (await controller.GetState(CancellationToken.None)).Value!;
        Assert.False(state.Enabled);
        Assert.Null(state.ImportedAt);
    }

    [Fact]
    public async Task Controller_Import_ReportsTheNewState()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        ServeFile(Header, "tt0133093\t8.7\t2100000");
        var controller = new ImdbDatasetController(Importer(), _store, _configuration, _health);

        var imported = (await controller.Import(CancellationToken.None)).Value!;

        Assert.Equal(ImdbImportStatus.Imported, imported.Status);
        Assert.Equal(1, imported.TitleCount);
        Assert.Null(imported.LastError);
        Assert.Equal(1, (await controller.GetState(CancellationToken.None)).Value!.TitleCount);
    }

    [Fact]
    public async Task ScheduledTask_RunsDailyAndFailsVisibly()
    {
        await _database.InitializeAsync(CancellationToken.None);
        _configuration.Current.EnableImdbDataset = true;
        _handler.On(_ => true, _ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var task = new ImdbDatasetTask(Importer());

        Assert.Equal(TaskTriggerInfoType.DailyTrigger, Assert.Single(task.GetDefaultTriggers()).Type);
        await Assert.ThrowsAsync<InvalidOperationException>(() => task.ExecuteAsync(new Progress<double>(), CancellationToken.None));

        _configuration.Current.EnableImdbDataset = false;
        await task.ExecuteAsync(new Progress<double>(), CancellationToken.None);
    }

    private static IEnumerable<string> TitleLines(int count)
        => Enumerable.Range(1, count).Select(i => "tt" + i.ToString("D7", System.Globalization.CultureInfo.InvariantCulture) + "\t7.0\t10");

    private static MemoryStream Gzip(params string[] lines) => GzipRaw(string.Join('\n', lines) + "\n");

    private static MemoryStream GzipRaw(string content)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            gzip.Write(bytes, 0, bytes.Length);
        }

        output.Position = 0;
        return output;
    }

    private void ServeFile(params string[] lines)
    {
        var bytes = Gzip(lines).ToArray();
        _handler.On(r => r.RequestUri!.AbsolutePath.EndsWith(ImdbDatasetImporter.FileName, StringComparison.Ordinal), _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    private ImdbDatasetImporter Importer()
    {
        var factory = new FakeHttpClientFactory(_handler, new Dictionary<string, Uri> { [ImdbDatasetImporter.ClientName] = ImdbDatasetImporter.BaseAddress });
        return new ImdbDatasetImporter(factory, _store, _configuration, _health, _clock, new CapturingLogger<ImdbDatasetImporter>()) { MinimumTitles = 1 };
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
