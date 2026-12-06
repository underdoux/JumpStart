using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Health;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class JumpStartControllerTests : IDisposable
{
    private const string SampleKey = "abc123SECRETvalue";

    private readonly TempDirectory _temp = new();
    private readonly FileSecretStore _secrets;
    private readonly PluginHealth _health = new();
    private readonly JumpStartController _controller;

    public JumpStartControllerTests()
    {
        _secrets = new FileSecretStore(_temp.Combine("secrets.json"), new CapturingLogger<FileSecretStore>(), TimeProvider.System);
        _controller = new JumpStartController(_health, new FakeDatabase(), _secrets, new FakeConfigurationAccessor());
    }

    public void Dispose()
    {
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
        Assert.Equal(3, health.SchemaVersion);
        Assert.True(health.DryRun);
        Assert.False(health.AutomaticOrganization);
    }

    private sealed class FakeDatabase : IJumpStartDatabase
    {
        public int SchemaVersion => 3;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeConfigurationAccessor : IPluginConfigurationAccessor
    {
        public PluginConfiguration Current { get; } = new();
    }
}
