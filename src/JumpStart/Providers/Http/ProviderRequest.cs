using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using JumpStart.Core.Enums;

namespace JumpStart.Providers.Http;

/// <summary>
/// One request to a provider API: a GET, or a POST with a JSON body (GraphQL).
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

    /// <summary>
    /// Gets a JSON body <b>without credentials</b>; when set, the request is a POST. Its SHA-256 is part of the cache key.
    /// </summary>
    public string? JsonBody { get; init; }

    /// <summary>Gets the key under which a successful response is cached.</summary>
    public string CacheKey => JsonBody is null
        ? PathAndQuery
        : PathAndQuery + "#" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonBody)));
}
