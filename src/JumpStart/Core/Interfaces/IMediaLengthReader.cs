using System;
using System.Threading;
using System.Threading.Tasks;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Reads how long a video file plays. Reading never changes the file.
/// </summary>
public interface IMediaLengthReader
{
    /// <summary>
    /// Reads the playing time of a video file.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The playing time, or <c>null</c> when it cannot be read.</returns>
    Task<TimeSpan?> ReadAsync(string path, CancellationToken cancellationToken);
}
