using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Providers.Http;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class ProviderHttpClientTests : IDisposable
{
    private const string Secret = "SECRETVALUE123";
    private readonly ProviderTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task TransientFailure_IsRetried()
    {
        var calls = 0;
        _host.Handler.On(_ => true, _ => ++calls < 3 ? FakeHttpHandler.Json(HttpStatusCode.ServiceUnavailable, "{}") : FakeHttpHandler.Json(HttpStatusCode.OK, "{\"ok\":true}"));

        var response = await _host.Http.GetAsync(Request(), CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task TooManyRequests_HonorsRetryAfter()
    {
        var calls = 0;
        _host.Handler.On(_ => true, _ =>
        {
            if (++calls == 1)
            {
                var limited = FakeHttpHandler.Json(HttpStatusCode.TooManyRequests, "{}");
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return limited;
            }

            return FakeHttpHandler.Json(HttpStatusCode.OK, "{}");
        });

        Assert.True((await _host.Http.GetAsync(Request(), CancellationToken.None)).IsSuccess);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task PersistentFailure_GivesUp_WithASafeMessage()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.BadGateway, "{}"));

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Http.GetAsync(Request(), CancellationToken.None));

        Assert.Equal(ProviderHttpClient.MaxAttempts, _host.Handler.Requests.Count);
        Assert.Equal("Tmdb is unavailable: HTTP 502.", ex.Message);
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(Secret, StringComparison.Ordinal) || m.Contains("movie/1", StringComparison.Ordinal));
        Assert.Equal("HTTP 502", _host.Health.Snapshot().Single().LastError);
    }

    [Fact]
    public async Task ConnectionError_IsRetriedThenReported()
    {
        _host.Handler.On(_ => true, _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host: api.example?api_key=" + Secret));

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Http.GetAsync(Request(), CancellationToken.None));

        Assert.DoesNotContain(Secret, ex.Message, StringComparison.Ordinal);
        Assert.Contains("NameResolutionError", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_host.Logger.Messages, m => m.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClientErrors_AreReturned_NotRetried()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.Unauthorized, "{}"));

        var response = await _host.Http.GetAsync(Request(), CancellationToken.None);

        Assert.Equal(401, response.StatusCode);
        Assert.Single(_host.Handler.Requests);
        Assert.Empty(_host.Cache.Entries);
    }

    [Fact]
    public async Task Cache_IsUsedAndSkippedWhenDisabled()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.OK, "{}"));

        await _host.Http.GetAsync(Request(), CancellationToken.None);
        var cached = await _host.Http.GetAsync(Request(), CancellationToken.None);
        await _host.Http.GetAsync(Request() with { CacheDuration = TimeSpan.Zero }, CancellationToken.None);

        Assert.True(cached.FromCache);
        Assert.Equal(2, _host.Handler.Requests.Count);
    }

    [Fact]
    public async Task Cancellation_IsNotSwallowed()
    {
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.OK, "{}"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _host.Http.GetAsync(Request(), cts.Token));
    }

    [Fact]
    public async Task BlockedProvider_SendsNothing()
    {
        _host.Health.ReportQuotaExhausted(MetadataSource.Tmdb, DateTimeOffset.UtcNow.AddHours(1));

        var ex = await Assert.ThrowsAsync<ProviderUnavailableException>(() => _host.Http.GetAsync(Request(), CancellationToken.None));

        Assert.True(ex.IsPermanent);
        Assert.Empty(_host.Handler.Requests);
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/original/a.jpg", true)]
    [InlineData("http://image.tmdb.org/t/p/original/a.jpg", false)]
    [InlineData("https://image.tmdb.org:8443/a.jpg", false)]
    [InlineData("https://user@image.tmdb.org/a.jpg", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://image.tmdb.org.evil.example/a.jpg", false)]
    [InlineData("file:///etc/passwd", false)]
    public void ArtworkDownloader_OnlyAllowsKnownHttpsHosts(string url, bool allowed)
    {
        Assert.Equal(allowed, ArtworkDownloader.IsAllowed(new Uri(url)));
    }

    [Fact]
    public async Task ArtworkDownloader_RejectsDisallowedUrlsWithoutRequest()
    {
        var downloader = new ArtworkDownloader(new FakeHttpClientFactory(_host.Handler, []));

        await Assert.ThrowsAsync<ArgumentException>(() => downloader.GetAsync("http://127.0.0.1/admin", CancellationToken.None));
        Assert.Empty(_host.Handler.Requests);
    }

    private static ProviderRequest Request() => new(MetadataSource.Tmdb, "movie/1", TimeSpan.FromHours(1))
    {
        Authorize = m => m.RequestUri = new Uri(m.RequestUri!.OriginalString + "?api_key=" + Secret, UriKind.Relative),
    };
}
