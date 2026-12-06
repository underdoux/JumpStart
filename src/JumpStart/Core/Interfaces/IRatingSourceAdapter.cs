using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// A provider of ratings for titles identified elsewhere.
/// </summary>
public interface IRatingSourceAdapter
{
    /// <summary>Gets the provider.</summary>
    MetadataSource Source { get; }

    /// <summary>Gets a value indicating whether the provider is enabled and has credentials.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Gets every rating the provider has for a title.
    /// </summary>
    /// <param name="kind">The kind of item.</param>
    /// <param name="ids">The title's identifiers.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ratings; empty if none.</returns>
    Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken);
}
