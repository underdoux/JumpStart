using System;
using System.Net.Http;
using JumpStart.Core.Enums;

namespace JumpStart.Providers.Http;

/// <summary>
/// One GET request to a provider API.
/// </summary>
/// <param name="Source">Provider.</param>
/// <param name="PathAndQuery">Relative path and query <b>without credentials</b>; also the cache key.</param>
/// <param name="CacheDuration">How long a successful response is cached; zero disables caching.</param>
internal sealed record ProviderRequest(MetadataSource Source, string PathAndQuery, TimeSpan CacheDuration)
{
    /// <summary>Gets a callback that adds credentials to the outgoing request (header or query parameter).</summary>
    public Action<HttpRequestMessage>? Authorize { get; init; }

    /// <summary>Gets a check that a 200 response body is worth caching.</summary>
    public Func<string, bool>? IsCacheable { get; init; }

    /// <summary>Gets a value indicating whether a cached response is skipped; a fresh response is still cached.</summary>
    public bool RefreshCache { get; init; }
}
