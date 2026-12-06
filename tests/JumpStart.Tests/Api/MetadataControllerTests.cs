using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Api;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Tests.Providers;
using JumpStart.Tests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace JumpStart.Tests.Api;

public sealed class MetadataControllerTests : IDisposable
{
    private readonly ProviderTestHost _host = new();
    private readonly MetadataController _controller;

    public MetadataControllerTests()
    {
        _controller = new MetadataController([_host.Tmdb, _host.Omdb], _host.Health, new InMemoryEnrichmentStore(), new EnrichmentSettingsSource(_host.Configuration), null!);
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public void Controller_RequiresAdministrator()
    {
        var authorize = typeof(MetadataController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, authorize.Policy);
    }

    [Fact]
    public async Task Providers_ReportConfigurationAndHealth_WithoutSecrets()
    {
        _host.Handler.On("/3/configuration", HttpStatusCode.OK, "{}");
        await _host.Tmdb.TestConnectionAsync(CancellationToken.None);
        _host.Configuration.Current.EnableOmdb = false;

        var providers = _controller.GetProviders().Value!;
        var json = JsonSerializer.Serialize(providers);

        Assert.True(providers.Single(p => p.Source == MetadataSource.Tmdb).Configured);
        Assert.NotNull(providers.Single(p => p.Source == MetadataSource.Tmdb).LastSuccess);
        Assert.False(providers.Single(p => p.Source == MetadataSource.Omdb).Configured);
        Assert.DoesNotContain(ProviderTestHost.TmdbKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderTestHost.OmdbKey, json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Nope")]
    [InlineData("1")]
    [InlineData("Tvdb")]
    public async Task Test_UnknownProvider_IsNotFound(string source)
    {
        Assert.IsType<NotFoundResult>((await _controller.TestProvider(source, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task Test_ReturnsTheAdapterResult()
    {
        _host.Handler.On("/3/configuration", HttpStatusCode.Unauthorized, "{}");

        var result = (await _controller.TestProvider("tmdb", CancellationToken.None)).Value!;

        Assert.False(result.Success);
        Assert.Contains("401", result.Message, StringComparison.Ordinal);
    }
}
