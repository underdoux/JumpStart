using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace JumpStart.Storage;

/// <summary>
/// Access to Jump Start's SQLite database.
/// </summary>
public interface IJumpStartDatabase
{
    /// <summary>Gets the applied schema version, or -1 before initialization.</summary>
    int SchemaVersion { get; }

    /// <summary>
    /// Checks integrity, quarantines a corrupt file, backs up and migrates the schema.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the database is ready.</returns>
    Task InitializeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens a connection with Jump Start's pragmas applied. The caller disposes it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An open connection.</returns>
    Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken);
}
