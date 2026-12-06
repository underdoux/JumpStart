using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Persists ratings, field provenance and identification outcomes. Failures never break enrichment.
/// </summary>
public interface IEnrichmentStore
{
    /// <summary>
    /// Replaces the stored ratings and provenance of one subject.
    /// </summary>
    /// <param name="subjectKey">Subject key, for example <c>movie:tmdb:603</c>.</param>
    /// <param name="ratings">All current ratings.</param>
    /// <param name="provenance">The provider of each merged field.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SaveEnrichmentAsync(string subjectKey, IReadOnlyList<ProviderRating> ratings, IReadOnlyList<FieldProvenance> provenance, CancellationToken cancellationToken);

    /// <summary>
    /// Records how an item was identified, or that it needs review.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SaveIdentificationAsync(IdentificationOutcome outcome, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the stored ratings and provenance of one subject.
    /// </summary>
    /// <param name="subjectKey">Subject key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored data, or <c>null</c> if nothing is stored or the store is unavailable.</returns>
    Task<StoredEnrichment?> GetEnrichmentAsync(string subjectKey, CancellationToken cancellationToken);
}
