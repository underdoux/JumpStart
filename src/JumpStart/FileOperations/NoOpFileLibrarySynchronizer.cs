using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>Test-only fallback for constructing the executor without Jellyfin services.</summary>
internal sealed class NoOpFileLibrarySynchronizer : IFileLibrarySynchronizer
{
    /// <inheritdoc />
    public bool ReportChangeBeginning(IReadOnlyList<PlanStep> steps) => true;

    /// <inheritdoc />
    public Task<bool> ReportChangeCompleteAsync(IReadOnlyList<PlanStep> steps, string? primaryDestination, CancellationToken cancellationToken)
        => Task.FromResult(true);
}
