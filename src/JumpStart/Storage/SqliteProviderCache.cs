using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// Provider response cache in SQLite with expiry and a size cap (least recently used entries are evicted).
/// Every failure is treated as a cache miss: the cache is disposable.
/// </summary>
public sealed partial class SqliteProviderCache : IProviderCache
{
    private const int EvictEveryWrites = 50;

    private readonly IJumpStartDatabase _database;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqliteProviderCache> _logger;
    private int _writes;

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteProviderCache"/> class.
    /// </summary>
    /// <param name="database">Database.</param>
    /// <param name="configuration">Configuration (size cap).</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    public SqliteProviderCache(IJumpStartDatabase database, IPluginConfigurationAccessor configuration, TimeProvider timeProvider, ILogger<SqliteProviderCache> logger)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<string?> GetAsync(MetadataSource source, string key, CancellationToken cancellationToken)
    {
        if (_database.SchemaVersion < 1)
        {
            return null;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var now = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
                using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    UPDATE provider_cache SET last_access = $now
                    WHERE provider = $provider AND cache_key = $key AND expires_at > $now
                    RETURNING payload;
                    """;
                command.Parameters.AddWithValue("$now", now);
                command.Parameters.AddWithValue("$provider", source.ToString());
                command.Parameters.AddWithValue("$key", key);
                return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
            }
        }
        catch (SqliteException ex)
        {
            LogCacheFailed(_logger, ex);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SetAsync(MetadataSource source, string key, string value, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_database.SchemaVersion < 1)
        {
            return;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var now = _timeProvider.GetUtcNow();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText =
                        """
                        INSERT INTO provider_cache (provider, cache_key, payload, size, expires_at, last_access)
                        VALUES ($provider, $key, $payload, $size, $expires, $now)
                        ON CONFLICT (provider, cache_key) DO UPDATE SET
                            payload = excluded.payload, size = excluded.size, expires_at = excluded.expires_at, last_access = excluded.last_access;
                        """;
                    command.Parameters.AddWithValue("$provider", source.ToString());
                    command.Parameters.AddWithValue("$key", key);
                    command.Parameters.AddWithValue("$payload", value);
                    command.Parameters.AddWithValue("$size", (long)value.Length * sizeof(char));
                    command.Parameters.AddWithValue("$expires", now.Add(timeToLive).ToUnixTimeSeconds());
                    command.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                if (Interlocked.Increment(ref _writes) % EvictEveryWrites == 0)
                {
                    await EvictAsync(connection, now.ToUnixTimeSeconds(), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (SqliteException ex)
        {
            LogCacheFailed(_logger, ex);
        }
    }

    /// <inheritdoc />
    public async Task RemoveProviderAsync(MetadataSource source, CancellationToken cancellationToken)
    {
        if (_database.SchemaVersion < 1)
        {
            return;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM provider_cache WHERE provider = $provider;";
                command.Parameters.AddWithValue("$provider", source.ToString());
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogCacheFailed(_logger, ex);
        }
    }

    /// <summary>
    /// Removes expired entries, then the least recently used ones until the cache fits its size cap.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    internal async Task EvictAsync(CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await EvictAsync(connection, _timeProvider.GetUtcNow().ToUnixTimeSeconds(), cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start provider cache is unavailable; continuing without it")]
    private static partial void LogCacheFailed(ILogger logger, Exception exception);

    private async Task EvictAsync(SqliteConnection connection, long now, CancellationToken cancellationToken)
    {
        var capBytes = (long)_configuration.Current.CacheSizeLimitMegabytes * 1024 * 1024;
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            DELETE FROM provider_cache WHERE expires_at <= $now;
            DELETE FROM provider_cache WHERE rowid IN (
                SELECT rowid FROM (
                    SELECT rowid, SUM(size) OVER (ORDER BY last_access DESC, rowid DESC) AS running
                    FROM provider_cache)
                WHERE running > $cap);
            """;
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$cap", capBytes);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
