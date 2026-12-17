using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Downloads IMDb's official ratings file and stores it.
/// </summary>
public interface IImdbDatasetImporter
{
    /// <summary>Gets a value indicating whether an import is running.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Imports the ratings file if the setting is on.
    /// </summary>
    /// <param name="force"><c>true</c> to download even when the stored file is less than a day old.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What happened; never throws for a download or file problem.</returns>
    Task<ImdbImportResult> ImportAsync(bool force, CancellationToken cancellationToken);
}
