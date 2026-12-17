using System.Threading;
using System.Threading.Tasks;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Receives an inbox file once the stability monitor has found it complete.
/// </summary>
public interface IStableFileHandler
{
    /// <summary>Handles one stable file.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file has been handled.</returns>
    Task HandleAsync(string path, CancellationToken cancellationToken);
}
