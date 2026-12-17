using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>Test-only fallback for constructing the executor without Jellyfin services.</summary>
internal sealed class NoOpFileLibrarySynchronizer : IFileLibrarySynchronizer
{
    /// <inheritdoc />
    public IReadOnlyList<UserDataSnapshot> CaptureUserData(string mediaPath) => [];

    /// <inheritdoc />
    public bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps) => true;

    /// <inheritdoc />
    public Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
        => Task.FromResult(true);
}
