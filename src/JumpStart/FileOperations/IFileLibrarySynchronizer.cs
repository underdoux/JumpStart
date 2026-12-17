using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>Notifies Jellyfin about organized file paths and waits for the primary item to be rediscovered.</summary>
public interface IFileLibrarySynchronizer
{
    /// <summary>
    /// Reads every user's watch data for the Jellyfin item at <paramref name="mediaPath"/> so it can be restored after
    /// the file moves, even when Jellyfin has no shared provider ID to reattach it by.
    /// </summary>
    /// <param name="mediaPath">The current path of the primary media file.</param>
    /// <returns>Non-empty watch data per user; empty when Jellyfin has no item for the path.</returns>
    /// <exception cref="UserDataSnapshotException">Jellyfin has an item for the path but its watch data could not be read.</exception>
    IReadOnlyList<UserDataSnapshot> CaptureUserData(string mediaPath);

    /// <summary>Marks each source and destination file path as changing before Jump Start mutates them.</summary>
    /// <param name="steps">The planned filesystem steps.</param>
    /// <returns>True when every affected folder was reported.</returns>
    bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps);

    /// <summary>
    /// Completes Jellyfin change notifications, requests targeted path refreshes, reattaches user data, and merges
    /// the captured watch data into the rediscovered item without removing anything a user has recorded on it.
    /// </summary>
    /// <param name="steps">The operation's journaled filesystem steps.</param>
    /// <param name="primaryDestination">The path at which the primary media file now lives, or null to skip rediscovery.</param>
    /// <param name="userData">Watch data captured before the move; restored only when the item is rediscovered.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the primary item was found and both user data reattachment and restore completed.</returns>
    Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken);
}
