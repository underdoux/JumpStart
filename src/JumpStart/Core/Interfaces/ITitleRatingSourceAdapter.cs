using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// A provider of ratings that shares no identifier with the identity provider, so it finds a title by its names and
/// year instead. It must answer only for an unambiguous match and return no rating otherwise.
/// </summary>
public interface ITitleRatingSourceAdapter : IRatingSourceAdapter
{
    /// <summary>
    /// Gets the provider's ratings for the title the identity provider described.
    /// </summary>
    /// <param name="title">The identity provider's record: kind, titles, original language and premiere date.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ratings; empty when the title is not found or the match is not certain.</returns>
    Task<IReadOnlyList<ProviderRating>> GetRatingsByTitleAsync(ProviderRecord title, CancellationToken cancellationToken);
}
