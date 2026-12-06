using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// A metadata provider. The aggregation engine only talks to providers through this interface.
/// </summary>
public interface IMetadataSourceAdapter
{
    /// <summary>Gets the provider.</summary>
    MetadataSource Source { get; }

    /// <summary>Gets a value indicating whether the provider is enabled and has credentials.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Searches by title (and year) for movies or series.
    /// </summary>
    /// <param name="query">The query; only <see cref="MediaKind.Movie"/> and <see cref="MediaKind.Series"/> are searched.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Candidates in the provider's relevance order; empty if the provider cannot search this kind.</returns>
    Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the provider's own ID from other providers' IDs, verified by the provider.
    /// </summary>
    /// <param name="kind">Movie or series.</param>
    /// <param name="ids">Known identifiers.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The provider ID, or <c>null</c> if the provider does not know the title.</returns>
    Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken);

    /// <summary>
    /// Gets details. For seasons and episodes <paramref name="providerItemId"/> is the series ID and the numbers come from the query.
    /// </summary>
    /// <param name="providerItemId">The provider's ID of the movie or series.</param>
    /// <param name="query">The query (kind, season and episode numbers, language).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Normalized details, or <c>null</c> if the title does not exist.</returns>
    Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the stored credentials with one inexpensive request.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken);
}
