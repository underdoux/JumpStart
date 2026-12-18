using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// A provider of extra artwork for titles identified elsewhere.
/// </summary>
public interface IArtworkSourceAdapter
{
    /// <summary>Gets the provider.</summary>
    MetadataSource Source { get; }

    /// <summary>Gets a value indicating whether the provider is enabled and has credentials.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Gets the images the provider has for a title.
    /// </summary>
    /// <param name="kind">The kind of item.</param>
    /// <param name="ids">The title's identifiers.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Images; empty if none.</returns>
    Task<IReadOnlyList<ArtworkCandidate>> GetArtworkAsync(MediaKind kind, ExternalIds ids, CancellationToken cancellationToken);
}
