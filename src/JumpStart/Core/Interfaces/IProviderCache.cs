using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Disposable cache of provider responses. Failures never break a request; a miss is always safe.
/// </summary>
public interface IProviderCache
{
    /// <summary>
    /// Gets a cached, unexpired value.
    /// </summary>
    /// <param name="source">Provider.</param>
    /// <param name="key">Cache key. Must not contain credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The value, or <c>null</c> on a miss.</returns>
    Task<string?> GetAsync(MetadataSource source, string key, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a value.
    /// </summary>
    /// <param name="source">Provider.</param>
    /// <param name="key">Cache key. Must not contain credentials.</param>
    /// <param name="value">Value.</param>
    /// <param name="timeToLive">How long the value stays valid.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SetAsync(MetadataSource source, string key, string value, TimeSpan timeToLive, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes every stored value of a provider, for example after the provider was turned off.
    /// </summary>
    /// <param name="source">Provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task RemoveProviderAsync(MetadataSource source, CancellationToken cancellationToken);
}
