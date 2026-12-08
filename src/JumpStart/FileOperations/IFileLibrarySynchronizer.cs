using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>Notifies Jellyfin about organized file paths and waits for the primary item to be rediscovered.</summary>
public interface IFileLibrarySynchronizer
{
    /// <summary>Marks each source and destination file path as changing before Jump Start mutates them.</summary>
    /// <param name="steps">The planned filesystem steps.</param>
    /// <returns>True when every affected folder was reported.</returns>
    bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps);

    /// <summary>Completes Jellyfin change notifications, requests targeted path refreshes, and reattaches user data.</summary>
    /// <param name="steps">The operation's journaled filesystem steps.</param>
    /// <param name="primaryDestination">The destination path of the primary media file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the primary destination item was found and user data reattachment completed.</returns>
    Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, CancellationToken cancellationToken);
}
