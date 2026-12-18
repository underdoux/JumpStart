using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// SQLite database with integrity check, pre-migration backup and forward-only migrations.
/// </summary>
public sealed partial class JumpStartDatabase : IJumpStartDatabase, IDisposable
{
    private const string SchemaVersionTableSql =
        """
        CREATE TABLE IF NOT EXISTS schema_version (
            id         INTEGER PRIMARY KEY CHECK (id = 1),
            version    INTEGER NOT NULL,
            applied_at TEXT    NOT NULL
        );
        """;

    private readonly string _databasePath;
    private readonly IReadOnlyList<SchemaMigration> _migrations;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private volatile int _schemaVersion = -1;

    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartDatabase"/> class.
    /// </summary>
    /// <param name="paths">Jump Start data paths.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="timeProvider">Clock.</param>
    public JumpStartDatabase(JumpStartPaths paths, ILogger<JumpStartDatabase> logger, TimeProvider timeProvider)
        : this(paths?.DatabasePath ?? throw new ArgumentNullException(nameof(paths)), SchemaMigrations.All, logger, timeProvider)
    {
    }

    internal JumpStartDatabase(string databasePath, IReadOnlyList<SchemaMigration> migrations, ILogger logger, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        ValidateMigrations(migrations);

        _databasePath = Path.GetFullPath(databasePath);
        _migrations = migrations;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public int SchemaVersion => _schemaVersion;

    /// <summary>Gets the newest schema version this build knows.</summary>
    internal int LatestKnownVersion => _migrations.Count == 0 ? 0 : _migrations[^1].Version;

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _initializeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);

            if (File.Exists(_databasePath) && !await PassesIntegrityCheckAsync(cancellationToken).ConfigureAwait(false))
            {
                QuarantineCorruptDatabase();
            }

            using var connection = CreateConnection(pooling: false);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, SchemaVersionTableSql, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(
                connection,
                "INSERT OR IGNORE INTO schema_version (id, version, applied_at) VALUES (1, 0, $now);",
                cancellationToken,
                ("$now", Now())).ConfigureAwait(false);

            var current = await ReadVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (current > LatestKnownVersion)
            {
                throw new InvalidOperationException(
                    $"The Jump Start database is at schema version {current}, newer than this plugin build supports ({LatestKnownVersion}). "
                    + "It was probably written by a newer Jump Start release. Downgrading is not supported.");
            }

            var pending = _migrations.Where(m => m.Version > current).ToList();
            if (pending.Count > 0 && current > 0)
            {
                BackupBeforeMigration(connection, current);
            }

            foreach (var migration in pending)
            {
                await ApplyMigrationAsync(connection, migration, cancellationToken).ConfigureAwait(false);
                current = migration.Version;
            }

            _schemaVersion = current;
            LogReady(_logger, _databasePath, current);
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (_schemaVersion < 0)
        {
            throw new InvalidOperationException("The Jump Start database has not been initialized.");
        }

        var connection = CreateConnection(pooling: true);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(
                connection,
                "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000; PRAGMA synchronous=FULL;",
                cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _initializeLock.Dispose();

    /// <summary>
    /// Builds the connection string Jump Start uses for a database file.
    /// </summary>
    /// <param name="databasePath">The database file.</param>
    /// <param name="pooling">Whether connections are pooled.</param>
    /// <returns>The connection string; pooled connections share one pool per string.</returns>
    internal static string ConnectionString(string databasePath, bool pooling)
        => new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = pooling,
        }.ToString();

    /// <summary>
    /// Closes the pooled connections of one database file, so its files can be moved or deleted.
    /// Other databases in the process, Jellyfin's own included, keep their pools.
    /// </summary>
    /// <param name="databasePath">The database file.</param>
    internal static void ClearPool(string databasePath)
    {
        using var connection = new SqliteConnection(ConnectionString(databasePath, pooling: true));
        SqliteConnection.ClearPool(connection);
    }

    private static void ValidateMigrations(IReadOnlyList<SchemaMigration> migrations)
    {
        for (var i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
            {
                throw new ArgumentException(
                    $"Migrations must be numbered 1, 2, 3, … without gaps; position {i} has version {migrations[i].Version}.",
                    nameof(migrations));
            }
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only called with constant SQL; values are bound as parameters.")]
    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ReadVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM schema_version WHERE id = 1;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static string UniquePath(string path)
    {
        var candidate = path;
        for (var i = 1; File.Exists(candidate); i++)
        {
            candidate = $"{path}.{i}";
        }

        return candidate;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Jump Start database ready at {Path} (schema version {Version})")]
    private static partial void LogReady(ILogger logger, string path, int version);

    [LoggerMessage(Level = LogLevel.Error, Message = "Jump Start database at {Path} failed its integrity check: {Detail}")]
    private static partial void LogIntegrityFailed(ILogger logger, string path, string detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Corrupt Jump Start database moved aside to {Path}; a new database will be created")]
    private static partial void LogQuarantined(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jump Start database backed up to {Path} before migration")]
    private static partial void LogBackedUp(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied Jump Start schema migration {Version}: {Name}")]
    private static partial void LogMigrationApplied(ILogger logger, int version, string name);

    private SqliteConnection CreateConnection(bool pooling)
        => new(ConnectionString(_databasePath, pooling));

    private async Task<bool> PassesIntegrityCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var connection = CreateConnection(pooling: false);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check;";
            var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
            if (string.Equals(result, "ok", StringComparison.Ordinal))
            {
                return true;
            }

            LogIntegrityFailed(_logger, _databasePath, result ?? "(no result)");
            return false;
        }
        catch (SqliteException ex)
        {
            LogIntegrityFailed(_logger, _databasePath, ex.Message);
            return false;
        }
    }

    private void QuarantineCorruptDatabase()
    {
        ClearPool(_databasePath);
        var suffix = ".corrupt-" + _timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        foreach (var path in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Move(path, UniquePath(path + suffix), overwrite: false);
            }
        }

        LogQuarantined(_logger, _databasePath + suffix);
    }

    private void BackupBeforeMigration(SqliteConnection connection, int currentVersion)
    {
        var backupPath = UniquePath($"{_databasePath}.bak-v{currentVersion}");
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        backup.Open();
        connection.BackupDatabase(backup);
        LogBackedUp(_logger, backupPath);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Migration SQL is a compile-time constant shipped with the plugin; never user input.")]
    private async Task ApplyMigrationAsync(SqliteConnection connection, SchemaMigration migration, CancellationToken cancellationToken)
    {
        var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var transactionScope = transaction.ConfigureAwait(false);
        try
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = migration.Sql;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE schema_version SET version = $version, applied_at = $now WHERE id = 1;";
                command.Parameters.AddWithValue("$version", migration.Version);
                command.Parameters.AddWithValue("$now", Now());
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            LogMigrationApplied(_logger, migration.Version, migration.Name);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private string Now() => _timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
}
