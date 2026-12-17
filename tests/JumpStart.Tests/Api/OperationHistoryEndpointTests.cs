using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Health;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class OperationHistoryEndpointTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly JumpStartDatabase _database;
    private readonly SqliteOperationJournal _journal;
    private readonly SafeFileOperationService _fileOperations;
    private readonly JumpStartController _controller;

    public OperationHistoryEndpointTests()
    {
        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger<JumpStartDatabase>.Instance, TimeProvider.System);
        _database.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
        _journal = new SqliteOperationJournal(_database, TimeProvider.System);
        _fileOperations = new SafeFileOperationService(_journal, new FakeConfigurationAccessor(), new NoOpFileOperationGateway());
        _controller = new JumpStartController(new PluginHealth(), _database, new NoSecrets(), new FakeConfigurationAccessor(), _journal, _fileOperations);
    }

    public void Dispose()
    {
        _fileOperations.Dispose();
        _database.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Controller_RequiresAdministratorPolicy()
    {
        var attribute = Assert.Single(typeof(JumpStartController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, ((AuthorizeAttribute)attribute).Policy);
    }

    [Fact]
    public async Task GetOperation_InboxMove_ReportsBothRoots()
    {
        var inbox = _temp.Combine("inbox");
        var movies = _temp.Combine("movies");
        var operationId = Guid.NewGuid();
        await _journal.BeginAsync(
            operationId,
            new OperationRoots(inbox, movies),
            [new PlanStep(PlanStepKind.MoveFile, Path.Combine(inbox, "in.mkv"), Path.Combine(movies, "out.mkv"))],
            CancellationToken.None);

        var result = await _controller.GetOperation(operationId, CancellationToken.None);

        var detail = Assert.IsType<OperationDetailResponse>(result.Value);
        Assert.Equal(inbox, detail.RootPath);
        Assert.Equal(movies, detail.DestinationRootPath);
    }

    [Fact]
    public async Task GetOperationHistory_EmptyJournal_ReturnsEmptyList()
    {
        var result = await _controller.GetOperationHistory(cancellationToken: CancellationToken.None);

        Assert.Empty(Assert.IsType<List<OperationHistoryResponse>>(result.Value));
    }

    [Fact]
    public async Task GetOperationHistory_ReturnsEntriesNewestFirst_WithoutStepDetail()
    {
        await SeedOperationAsync("ee", OperationState.Completed);
        await SeedOperationAsync("ff", OperationState.NeedsAttention, "an error happened");

        var result = await _controller.GetOperationHistory(cancellationToken: CancellationToken.None);

        var value = Assert.IsType<List<OperationHistoryResponse>>(result.Value);
        Assert.Equal(2, value.Count);
        Assert.Equal(SeedId("ff"), value[0].Id);
        Assert.Equal(OperationState.NeedsAttention, value[0].State);
        Assert.Equal("an error happened", value[0].ErrorMessage);
        Assert.Equal(2, value[0].StepCount);
        Assert.Equal(2, value[0].FinishedStepCount);
        Assert.Equal(OperationState.Completed, value[1].State);
    }

    [Fact]
    public async Task GetOperationHistory_ClampsLimit()
    {
        for (var index = 0; index < 3; index++)
        {
            await SeedOperationAsync(index.ToString("x2", System.Globalization.CultureInfo.InvariantCulture), OperationState.RolledBack);
        }

        var result = await _controller.GetOperationHistory(limit: 2, cancellationToken: CancellationToken.None);

        Assert.Equal(2, Assert.IsType<List<OperationHistoryResponse>>(result.Value).Count);
    }

    [Fact]
    public async Task GetOperation_UnknownId_IsNotFound()
    {
        Assert.IsType<NotFoundResult>((await _controller.GetOperation(Guid.NewGuid(), CancellationToken.None)).Result);
    }

    [Fact]
    public async Task GetOperation_ReturnsOrderedSteps()
    {
        await SeedOperationAsync("ab", OperationState.Completed);

        var result = await _controller.GetOperation(SeedId("ab"), CancellationToken.None);

        var value = Assert.IsType<OperationDetailResponse>(result.Value);

        Assert.Equal(2, value.Steps.Count);
        Assert.Equal(PlanStepKind.CreateDirectory, value.Steps[0].Kind);
        Assert.Equal(OperationStepState.Done, value.Steps[0].State);
        Assert.Equal(PlanStepKind.MoveFile, value.Steps[1].Kind);
        Assert.Equal(OperationStepState.Done, value.Steps[1].State);
        Assert.NotNull(value.Steps[1].SourcePath);
    }

    [Fact]
    public async Task RollbackOperation_WithoutApproval_IsConflict()
    {
        var operationId = Guid.NewGuid();
        var root = _temp.Combine("rollback-root");
        Directory.CreateDirectory(root);
        await _journal.BeginAsync(operationId, root, [new PlanStep(PlanStepKind.CreateDirectory, null, Path.Combine(root, "new"))], CancellationToken.None);

        var result = await _controller.RollbackOperation(operationId, approved: false, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task RollbackOperation_UnknownId_IsNotFound()
    {
        Assert.IsType<NotFoundResult>((await _controller.RollbackOperation(Guid.NewGuid(), approved: true, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task RollbackOperation_DryRunEnabled_IsConflict()
    {
        var operationId = SeedId("cd");
        var root = _temp.Combine("dry-root");
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "Movie.mkv");
        await File.WriteAllTextAsync(source, "video", CancellationToken.None);
        await _journal.BeginAsync(operationId, root, [new PlanStep(PlanStepKind.MoveFile, source, Path.Combine(root, "out.mkv"))], CancellationToken.None);
        await _journal.UpdateOperationAsync(operationId, OperationState.Completed, null, CancellationToken.None);

        // The default configuration keeps DryRun on, so the rollback must refuse before touching anything.
        var result = await _controller.RollbackOperation(operationId, approved: true, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.True(File.Exists(source));
    }

    private static Guid SeedId(string suffix)
        => Guid.ParseExact("ffffffffffffffffffffffffffffff" + suffix, "N");

    private async Task SeedOperationAsync(string suffix, OperationState state, string? error = null)
    {
        var operationId = SeedId(suffix);
        var root = _temp.Combine("root-" + suffix);
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "Movie.mkv");
        var destination = Path.Combine(root, "out", "Movie.mkv");
        await File.WriteAllTextAsync(source, "video", CancellationToken.None);
        var steps = new[]
        {
            new PlanStep(PlanStepKind.CreateDirectory, null, Path.GetDirectoryName(destination)!),
            new PlanStep(PlanStepKind.MoveFile, source, destination),
        };
        await _journal.BeginAsync(operationId, root, steps, CancellationToken.None);
        await _journal.UpdateStepAsync(operationId, 0, OperationStepState.Done, null, null, null, false, true, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(source, CancellationToken.None);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var info = new FileInfo(source);
        await _journal.UpdateStepAsync(operationId, 1, OperationStepState.Done, info.Length, info.LastWriteTimeUtc.Ticks, hash, false, false, CancellationToken.None);
        await _journal.UpdateOperationAsync(operationId, state, error, CancellationToken.None);
    }

    private sealed class NoSecrets : JumpStart.Core.Interfaces.ISecretStore
    {
        public IReadOnlyDictionary<SecretKind, bool> GetStatus() => new Dictionary<SecretKind, bool>();

        public string? GetSecret(SecretKind kind) => null;

        public Task SetSecretAsync(SecretKind kind, string value, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> RemoveSecretAsync(SecretKind kind, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class FakeConfigurationAccessor : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current { get; } = new();
    }
}
