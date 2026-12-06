using JumpStart.Storage;

namespace JumpStart.Health;

/// <summary>
/// Thread-safe snapshot of the plugin's runtime health, shown on the dashboard.
/// </summary>
public sealed class PluginHealth
{
    private readonly System.Threading.Lock _lock = new();
    private DatabaseState _databaseState = DatabaseState.NotInitialized;
    private string? _databaseError;

    /// <summary>Gets the database state.</summary>
    public DatabaseState DatabaseState
    {
        get
        {
            lock (_lock)
            {
                return _databaseState;
            }
        }
    }

    /// <summary>Gets the last database initialization error, if any.</summary>
    public string? DatabaseError
    {
        get
        {
            lock (_lock)
            {
                return _databaseError;
            }
        }
    }

    /// <summary>Records a successful database initialization.</summary>
    public void ReportDatabaseReady()
    {
        lock (_lock)
        {
            _databaseState = DatabaseState.Ready;
            _databaseError = null;
        }
    }

    /// <summary>Records a failed database initialization.</summary>
    /// <param name="error">A message safe to show to administrators.</param>
    public void ReportDatabaseFailed(string error)
    {
        lock (_lock)
        {
            _databaseState = DatabaseState.Failed;
            _databaseError = error;
        }
    }
}
