using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Stores provider credentials outside the plugin configuration, which Jellyfin returns to the browser.
/// </summary>
public interface ISecretStore
{
    /// <summary>
    /// Gets, for every known secret kind, whether a value is stored. Never exposes values.
    /// </summary>
    /// <returns>Configured state per kind.</returns>
    IReadOnlyDictionary<SecretKind, bool> GetStatus();

    /// <summary>
    /// Gets a stored secret for internal use by provider adapters. Must never be logged or returned to clients.
    /// </summary>
    /// <param name="kind">The secret kind.</param>
    /// <returns>The value, or <c>null</c> if not set.</returns>
    string? GetSecret(SecretKind kind);

    /// <summary>
    /// Stores or replaces a secret.
    /// </summary>
    /// <param name="kind">The secret kind.</param>
    /// <param name="value">The value; surrounding whitespace is trimmed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the secret is persisted.</returns>
    /// <exception cref="System.ArgumentException">The value is empty, too long or contains whitespace or control characters.</exception>
    Task SetSecretAsync(SecretKind kind, string value, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a stored secret.
    /// </summary>
    /// <param name="kind">The secret kind.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if a value was removed.</returns>
    Task<bool> RemoveSecretAsync(SecretKind kind, CancellationToken cancellationToken);
}
