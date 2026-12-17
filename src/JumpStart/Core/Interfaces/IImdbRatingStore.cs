using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Keeps the imported IMDb ratings file. A new import never touches the ratings in use until it is complete.
/// </summary>
public interface IImdbRatingStore
{
    /// <summary>
    /// Gets the stored rating of one title.
    /// </summary>
    /// <param name="titleId">The IMDb title ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rating; <c>null</c> if the title or the whole file is missing.</returns>
    Task<ImdbRatingRow?> FindAsync(string titleId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the stored file's import time and size.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The state; <c>null</c> if no file was imported.</returns>
    Task<ImdbDatasetState?> GetStateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Replaces every stored rating. The rows are written beside the ratings in use, which are swapped out only
    /// after the last row; if reading the rows throws, the ratings in use stay as they are.
    /// </summary>
    /// <param name="rows">The new rows.</param>
    /// <param name="importedAt">The import time to record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The state after the swap.</returns>
    Task<ImdbDatasetState> ReplaceAllAsync(IEnumerable<ImdbRatingRow> rows, DateTimeOffset importedAt, CancellationToken cancellationToken);
}
