using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Aggregation;

/// <summary>
/// Identifies items and merges metadata from every enabled provider.
/// </summary>
public interface IMetadataEnricher
{
    /// <summary>
    /// Identifies an item and returns merged metadata.
    /// </summary>
    /// <param name="query">What is known about the item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result, or <c>null</c> if the item could not be identified with enough confidence.</returns>
    /// <exception cref="ProviderUnavailableException">The identity provider could not be reached or refused the request.</exception>
    Task<EnrichmentResult?> EnrichAsync(MediaQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Lists candidates for manual identification (movies and series).
    /// </summary>
    /// <param name="query">The search.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Scored candidates, best first.</returns>
    Task<IReadOnlyList<ScoredCandidate>> SearchAsync(MediaQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Lists artwork for an item that already has a TMDB ID (itself, or its series for seasons and episodes).
    /// </summary>
    /// <param name="query">The item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Artwork candidates; empty if the item is not identified.</returns>
    Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaQuery query, CancellationToken cancellationToken);
}
