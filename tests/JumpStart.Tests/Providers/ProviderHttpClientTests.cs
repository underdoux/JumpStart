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
    public async Task RefreshCache_SkipsTheCachedResponse_AndStoresTheNewOne()
    {
        var calls = 0;
        _host.Handler.On(_ => true, _ => FakeHttpHandler.Json(HttpStatusCode.OK, "{\"call\":" + Interlocked.Increment(ref calls) + "}"));

        await _host.Http.GetAsync(Request(), CancellationToken.None);
        var refreshed = await _host.Http.GetAsync(Request() with { RefreshCache = true }, CancellationToken.None);
        var cached = await _host.Http.GetAsync(Request(), CancellationToken.None);

        Assert.False(refreshed.FromCache);
        Assert.Equal("{\"call\":2}", refreshed.Body);
        Assert.True(cached.FromCache);
        Assert.Equal("{\"call\":2}", cached.Body);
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
    [InlineData("https://assets.fanart.tv/fanart/movies/603/moviedisc/a.png", true)]
    [InlineData("http://assets.fanart.tv/fanart/movies/603/moviedisc/a.png", false)]
    [InlineData("https://fanart.tv/a.png", false)]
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

    [Fact]
    public async Task RequestsInFlight_StayWithinTheConfiguredLimit_AcrossProviders()
    {
        using var handler = new HoldingHandler();
        var factory = new FakeHttpClientFactory(handler, new System.Collections.Generic.Dictionary<string, Uri>
        {
            [ProviderHttpClient.ClientName(MetadataSource.Tmdb)] = new("https://tmdb.test/"),
            [ProviderHttpClient.ClientName(MetadataSource.Omdb)] = new("https://omdb.test/"),
        });
        var configuration = new FakeConfigurationAccessor(new JumpStart.Configuration.PluginConfiguration { MaxConcurrentProviderRequests = 2 });
        using var http = new ProviderHttpClient(factory, new InMemoryProviderCache(), new JumpStart.Health.ProviderHealthMonitor(TimeProvider.System), configuration, TimeProvider.System, new CapturingLogger<ProviderHttpClient>());

        var requests = Enumerable.Range(0, 6)
            .Select(i => http.GetAsync(new ProviderRequest(i % 2 == 0 ? MetadataSource.Tmdb : MetadataSource.Omdb, "item/" + i, TimeSpan.Zero), CancellationToken.None))
            .ToList();
        await handler.WaitForInFlightAsync(2);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.InFlight);

        handler.Release(6);
        await Task.WhenAll(requests);

        Assert.Equal(2, handler.MostInFlight);
        Assert.Equal(6, handler.Calls);
    }

    [Fact]
    public async Task JsonBody_IsPosted_AndCachedUnderItsHash()
    {
        string? sent = null;
        _host.Handler.On(_ => true, r =>
        {
            sent = r.Method + " " + r.Content!.ReadAsStringAsync().Result;
            return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"data\":{}}");
        });
        var first = new ProviderRequest(MetadataSource.AniList, string.Empty, TimeSpan.FromHours(1)) { JsonBody = "{\"query\":\"a\"}" };
        var second = first with { JsonBody = "{\"query\":\"b\"}" };

        await _host.Http.GetAsync(first, CancellationToken.None);
        await _host.Http.GetAsync(first, CancellationToken.None);
        await _host.Http.GetAsync(second, CancellationToken.None);

        Assert.Equal("POST {\"query\":\"b\"}", sent);
        Assert.Equal(2, _host.Handler.Requests.Count);
        Assert.Equal(2, _host.Cache.Entries.Count);
        Assert.All(_host.Cache.Entries.Keys, k => Assert.DoesNotContain("query", k, StringComparison.Ordinal));
        Assert.Equal("https://graphql.anilist.co/", _host.Handler.RequestUris.First());
    }

    private static ProviderRequest Request() => new(MetadataSource.Tmdb, "movie/1", TimeSpan.FromHours(1))
    {
        Authorize = m => m.RequestUri = new Uri(m.RequestUri!.OriginalString + "?api_key=" + Secret, UriKind.Relative),
    };

    private sealed class HoldingHandler : HttpMessageHandler
    {
        private readonly SemaphoreSlim _release = new(0);
        private int _inFlight;
        private int _mostInFlight;
        private int _calls;

        public int InFlight => Volatile.Read(ref _inFlight);

        public int MostInFlight => Volatile.Read(ref _mostInFlight);

        public int Calls => Volatile.Read(ref _calls);

        public void Release(int count) => _release.Release(count);

        public async Task WaitForInFlightAsync(int count)
        {
            for (var i = 0; i < 500 && InFlight < count; i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var now = Interlocked.Increment(ref _inFlight);
            int seen;
            while (now > (seen = Volatile.Read(ref _mostInFlight)) && Interlocked.CompareExchange(ref _mostInFlight, now, seen) != seen)
            {
            }

            try
            {
                await _release.WaitAsync(cancellationToken);
                return FakeHttpHandler.Json(HttpStatusCode.OK, "{}");
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _release.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
