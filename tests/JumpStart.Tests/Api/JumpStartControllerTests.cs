using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.FileOperations;
using JumpStart.Health;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class JumpStartControllerTests : IDisposable
{
    private const string SampleKey = "abc123SECRETvalue";

    private readonly TempDirectory _temp = new();
    private readonly FileSecretStore _secrets;
    private readonly PluginHealth _health = new();
    private readonly JumpStartDatabase _database;
    private readonly SqliteOperationJournal _journal;
    private readonly SafeFileOperationService _fileOperations;
    private readonly JumpStartController _controller;

    public JumpStartControllerTests()
    {
        _secrets = new FileSecretStore(_temp.Combine("secrets.json"), new CapturingLogger<FileSecretStore>(), TimeProvider.System);
        _database = new JumpStartDatabase(_temp.Combine("data", "jumpstart.db"), SchemaMigrations.All, NullLogger<JumpStartDatabase>.Instance, TimeProvider.System);
        _database.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
        _journal = new SqliteOperationJournal(_database, TimeProvider.System);
        _fileOperations = new SafeFileOperationService(_journal, new FakeConfigurationAccessor(), new NoOpFileOperationGateway());
        _controller = new JumpStartController(_health, _database, _secrets, new FakeConfigurationAccessor(), _journal, _fileOperations);
    }

    public void Dispose()
    {
        _fileOperations.Dispose();
        _database.Dispose();
        _secrets.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Controller_RequiresAdministratorPolicy()
    {
        var attribute = Assert.Single(typeof(JumpStartController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, ((AuthorizeAttribute)attribute).Policy);
    }

    [Fact]
    public async Task SetSecret_ValidValue_StoresIt()
    {
        var result = await _controller.SetSecret("tmdbapikey", new SecretUpdateRequest { Value = SampleKey }, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(SampleKey, _secrets.GetSecret(SecretKind.TmdbApiKey));
    }

    [Theory]
    [InlineData("NotAKind")]
    [InlineData("99")]
    [InlineData("1")]
    public async Task SetSecret_UnknownKind_IsNotFound(string kind)
    {
        var result = await _controller.SetSecret(kind, new SecretUpdateRequest { Value = SampleKey }, CancellationToken.None);
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task SetSecret_InvalidValue_IsBadRequestWithoutEchoingValue()
    {
        var result = await _controller.SetSecret("TmdbApiKey", new SecretUpdateRequest { Value = "secret with space" }, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.DoesNotContain("secret with space", bad.Value?.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("The value contains whitespace or control characters.", bad.Value);
    }

    [Theory]
    [InlineData("", "The value is empty.")]
    [InlineData("   ", "The value is empty.")]
    public async Task SetSecret_EmptyValue_GivesAPlainReason(string value, string reason)
    {
        var result = await _controller.SetSecret("TmdbApiKey", new SecretUpdateRequest { Value = value }, CancellationToken.None);

        Assert.Equal(reason, Assert.IsType<BadRequestObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetSecretStatus_ReturnsBooleansAndNeverValues()
    {
        await _secrets.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey, CancellationToken.None);

        var status = _controller.GetSecretStatus().Value!;
        var json = JsonSerializer.Serialize(status);

        Assert.True(status["TmdbApiKey"]);
        Assert.False(status["OmdbApiKey"]);
        Assert.DoesNotContain(SampleKey, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RemoveSecret_NotSet_IsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.RemoveSecret("OmdbApiKey", CancellationToken.None));
    }

    [Fact]
    public void GetHealth_ReportsStateAndSafetySettings()
    {
        _health.ReportDatabaseReady();

        var health = _controller.GetHealth().Value!;

        Assert.Equal(DatabaseState.Ready, health.DatabaseState);
        Assert.Equal(SchemaMigrations.All.Count, health.SchemaVersion);
        Assert.True(health.DryRun);
        Assert.False(health.AutomaticOrganization);
    }

    private sealed class FakeDatabase : IJumpStartDatabase
    {
        public int SchemaVersion => SchemaMigrations.All.Count;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeConfigurationAccessor : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current { get; } = new();
    }
}
