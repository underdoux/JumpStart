using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using Microsoft.Extensions.Logging;

namespace JumpStart.Providers.Http;

/// <summary>
/// Sends provider requests with caching, rate limiting, a limit on requests in flight
/// (<see cref="PluginConfiguration.MaxConcurrentProviderRequests"/>), timeouts and retries (docs/ARCHITECTURE.md §8).
/// Request URLs and credentials are never logged or put into exception messages.
/// </summary>
internal sealed partial class ProviderHttpClient : IDisposable
{
    /// <summary>Attempts per request, the first included.</summary>
    public const int MaxAttempts = 3;

    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _maxRetryAfter = TimeSpan.FromSeconds(30);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IProviderCache _cache;
    private readonly ProviderHealthMonitor _health;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ConcurrencyGate _inFlight = new();
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ProviderHttpClient> _logger;
    private readonly ConcurrentDictionary<MetadataSource, RateLimiter> _limiters = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderHttpClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory; one named client per provider (<see cref="ClientName"/>).</param>
    /// <param name="cache">Response cache.</param>
    /// <param name="health">Provider health.</param>
    /// <param name="configuration">Plugin configuration; read for the limit on requests in flight.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    public ProviderHttpClient(
        IHttpClientFactory httpClientFactory,
        IProviderCache cache,
        ProviderHealthMonitor health,
        IPluginConfigurationAccessor configuration,
        TimeProvider timeProvider,
        ILogger<ProviderHttpClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _health = health;
        _configuration = configuration;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Gets or sets the base delay between retries. Tests set it to zero.</summary>
    internal TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets the named HTTP client of a provider.
    /// </summary>
    /// <param name="source">Provider.</param>
    /// <returns>The client name.</returns>
    public static string ClientName(MetadataSource source) => "JumpStart." + source;

    /// <summary>
    /// Sends the request (a GET, or a POST when it has a JSON body), or answers from the cache.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response for any status that is not a transient failure (2xx, 4xx other than 408/429).</returns>
    /// <exception cref="ProviderUnavailableException">The provider is blocked, timed out or kept failing.</exception>
    public async Task<ProviderResponse> GetAsync(ProviderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CacheDuration > TimeSpan.Zero && !request.RefreshCache)
        {
            var cached = await _cache.GetAsync(request.Source, request.CacheKey, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
            {
                return new ProviderResponse(200, cached, FromCache: true);
            }
        }

        if (_health.IsBlocked(request.Source))
        {
            throw new ProviderUnavailableException($"{request.Source} is paused until its daily request limit resets.") { IsPermanent = true };
        }

        var response = await SendWithRetriesAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.IsSuccess
            && request.CacheDuration > TimeSpan.Zero
            && (request.IsCacheable?.Invoke(response.Body) ?? true))
        {
            await _cache.SetAsync(request.Source, request.CacheKey, response.Body, request.CacheDuration, cancellationToken).ConfigureAwait(false);
        }

        return response;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var limiter in _limiters.Values)
        {
            limiter.Dispose();
        }
    }

    private static RateLimiter CreateLimiter(MetadataSource source)
    {
        // Conservative defaults below each provider's documented or observed limits (docs/PROVIDER_ANALYSIS.md §2):
        // AniList currently allows 30 requests a minute, Trakt 1,000 GET requests in 5 minutes.
        var (tokens, period) = source switch
        {
            MetadataSource.Tmdb => (20, TimeSpan.FromSeconds(1)),
            MetadataSource.AniList => (1, TimeSpan.FromSeconds(2)),
            MetadataSource.Trakt => (3, TimeSpan.FromSeconds(1)),
            _ => (5, TimeSpan.FromSeconds(1)),
        };
        return new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = tokens,
            TokensPerPeriod = tokens,
            ReplenishmentPeriod = period,
            QueueLimit = 10_000,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });
    }

    private static bool IsTransient(HttpStatusCode status)
        => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Source} request attempt {Attempt}/{MaxAttempts} failed: {Failure}")]
    private static partial void LogAttemptFailed(ILogger logger, MetadataSource source, int attempt, int maxAttempts, string failure);

    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Retry jitter, not security.")]
    private TimeSpan Backoff(int attempt) => (RetryBaseDelay * Math.Pow(2, attempt - 1)) + (RetryBaseDelay * Random.Shared.NextDouble() / 4);

    private TimeSpan RetryAfter(HttpResponseMessage response, int attempt)
    {
        var header = response.Headers.RetryAfter;
        var delay = header?.Delta
            ?? (header?.Date is DateTimeOffset date ? date - _timeProvider.GetUtcNow() : Backoff(attempt));
        return delay < TimeSpan.Zero ? TimeSpan.Zero : (delay > _maxRetryAfter ? _maxRetryAfter : delay);
    }

    private async Task<ProviderResponse> SendWithRetriesAsync(ProviderRequest request, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(ClientName(request.Source));
        var limiter = _limiters.GetOrAdd(request.Source, CreateLimiter);
        string failure = "no response";

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            using (var lease = await limiter.AcquireAsync(1, cancellationToken).ConfigureAwait(false))
            {
                if (!lease.IsAcquired)
                {
                    throw new ProviderUnavailableException($"{request.Source} request queue is full.");
                }
            }

            TimeSpan delay;
            using var inFlight = await _inFlight.EnterAsync(() => _configuration.Current.MaxConcurrentProviderRequests, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_requestTimeout);
            try
            {
                using var message = new HttpRequestMessage(request.JsonBody is null ? HttpMethod.Get : HttpMethod.Post, new Uri(request.PathAndQuery, UriKind.Relative));
                if (request.JsonBody is not null)
                {
                    message.Content = new StringContent(request.JsonBody, Encoding.UTF8, "application/json");
                }

                request.Authorize?.Invoke(message);
                using var response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);

                if (!IsTransient(response.StatusCode))
                {
                    var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    var status = (int)response.StatusCode;
                    if (status is >= 200 and < 300 or 404)
                    {
                        _health.ReportSuccess(request.Source);
                    }
                    else
                    {
                        _health.ReportFailure(request.Source, string.Create(CultureInfo.InvariantCulture, $"HTTP {status}"));
                    }

                    return new ProviderResponse(status, body, FromCache: false);
                }

                failure = string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)response.StatusCode}");
                delay = response.StatusCode == HttpStatusCode.TooManyRequests ? RetryAfter(response, attempt) : Backoff(attempt);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failure = "timed out";
                delay = Backoff(attempt);
            }
            catch (HttpRequestException ex)
            {
                // The exception message can contain the host; it is safe, but the request URI is never included.
                failure = "connection failed (" + ex.HttpRequestError + ")";
                delay = Backoff(attempt);
            }

            // Leave the gate before waiting to retry, so a backoff never holds a slot.
            inFlight.Dispose();
            LogAttemptFailed(_logger, request.Source, attempt, MaxAttempts, failure);
            if (attempt < MaxAttempts)
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }

        _health.ReportFailure(request.Source, failure);
        throw new ProviderUnavailableException($"{request.Source} is unavailable: {failure}.");
    }
}
