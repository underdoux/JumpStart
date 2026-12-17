using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// Keeps IMDb's ratings file in two table slots (migration 5). An import fills the slot that is not in use, in
/// batches so other writers are never held up for long, and then points <c>imdb_dataset_state</c> at it in one
/// short transaction.
/// </summary>
public sealed partial class SqliteImdbRatingStore : IImdbRatingStore, IDisposable
{
    /// <summary>The first schema version that has the IMDb tables.</summary>
    public const int RequiredSchemaVersion = 5;

    private const int BatchSize = 20_000;

    private const string FindSql =
        """
        SELECT rating, votes FROM imdb_ratings_0
        WHERE title_id = $id AND (SELECT active_slot FROM imdb_dataset_state WHERE id = 1) = 0
        UNION ALL
        SELECT rating, votes FROM imdb_ratings_1
        WHERE title_id = $id AND (SELECT active_slot FROM imdb_dataset_state WHERE id = 1) = 1;
        """;

    private const string DeleteSlot0Sql = "DELETE FROM imdb_ratings_0;";
    private const string DeleteSlot1Sql = "DELETE FROM imdb_ratings_1;";
    private const string InsertSlot0Sql = "INSERT OR REPLACE INTO imdb_ratings_0 (title_id, rating, votes) VALUES ($id, $rating, $votes);";
    private const string InsertSlot1Sql = "INSERT OR REPLACE INTO imdb_ratings_1 (title_id, rating, votes) VALUES ($id, $rating, $votes);";

    private const string StateSql = "SELECT active_slot, imported_at, title_count FROM imdb_dataset_state WHERE id = 1;";

    private const string SwapSql =
        """
        INSERT INTO imdb_dataset_state (id, active_slot, imported_at, title_count) VALUES (1, $slot, $at, $count)
        ON CONFLICT (id) DO UPDATE SET active_slot = excluded.active_slot, imported_at = excluded.imported_at, title_count = excluded.title_count;
        """;

    private readonly IJumpStartDatabase _database;
    private readonly ILogger<SqliteImdbRatingStore> _logger;
    private readonly SemaphoreSlim _importLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteImdbRatingStore"/> class.
    /// </summary>
    /// <param name="database">The plugin database.</param>
    /// <param name="logger">Logger.</param>
    public SqliteImdbRatingStore(IJumpStartDatabase database, ILogger<SqliteImdbRatingStore> logger)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<ImdbRatingRow?> FindAsync(string titleId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(titleId);
        if (_database.SchemaVersion < RequiredSchemaVersion)
        {
            return null;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = FindSql;
                    command.Parameters.AddWithValue("$id", titleId);
                    var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                            ? new ImdbRatingRow(titleId, reader.GetDouble(0), reader.GetInt64(1))
                            : null;
                    }
                }
            }
        }
        catch (SqliteException ex)
        {
            LogReadFailed(_logger, ex);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<ImdbDatasetState?> GetStateAsync(CancellationToken cancellationToken)
    {
        if (_database.SchemaVersion < RequiredSchemaVersion)
        {
            return null;
        }

        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var state = await ReadStateAsync(connection, cancellationToken).ConfigureAwait(false);
            return state?.State;
        }
    }

    /// <inheritdoc />
    public async Task<ImdbDatasetState> ReplaceAllAsync(IEnumerable<ImdbRatingRow> rows, DateTimeOffset importedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_database.SchemaVersion < RequiredSchemaVersion)
        {
            throw new InvalidOperationException("The plugin database is not ready for the IMDb ratings file.");
        }

        await _importLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var current = await ReadStateAsync(connection, cancellationToken).ConfigureAwait(false);
                var slot = current is null ? 0 : 1 - current.Value.Slot;
                await ClearSlotAsync(connection, slot, cancellationToken).ConfigureAwait(false);

                var count = await InsertAsync(connection, slot, rows, cancellationToken).ConfigureAwait(false);
                if (count == 0)
                {
                    throw new InvalidOperationException("The IMDb ratings file held no ratings, so the stored ratings were kept.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                var swap = connection.CreateCommand();
                await using (swap.ConfigureAwait(false))
                {
                    swap.CommandText = SwapSql;
                    swap.Parameters.AddWithValue("$slot", slot);
                    swap.Parameters.AddWithValue("$at", importedAt.ToUnixTimeSeconds());
                    swap.Parameters.AddWithValue("$count", count);
                    await swap.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                return new ImdbDatasetState(DateTimeOffset.FromUnixTimeSeconds(importedAt.ToUnixTimeSeconds()), count);
            }
        }
        finally
        {
            _importLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _importLock.Dispose();

    private static async Task<long> InsertAsync(SqliteConnection connection, int slot, IEnumerable<ImdbRatingRow> rows, CancellationToken cancellationToken)
    {
        long count = 0;
        using var enumerator = rows.GetEnumerator();
        var more = true;
        while (more)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.Transaction = transaction;
                    if (slot == 0)
                    {
                        command.CommandText = InsertSlot0Sql;
                    }
                    else
                    {
                        command.CommandText = InsertSlot1Sql;
                    }

                    var id = command.Parameters.Add("$id", SqliteType.Text);
                    var rating = command.Parameters.Add("$rating", SqliteType.Real);
                    var votes = command.Parameters.Add("$votes", SqliteType.Integer);
                    await command.PrepareAsync(cancellationToken).ConfigureAwait(false);

                    var inBatch = 0;
                    while (inBatch < BatchSize && (more = enumerator.MoveNext()))
                    {
                        var row = enumerator.Current;
                        id.Value = row.TitleId;
                        rating.Value = row.Rating;
                        votes.Value = row.Votes;
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        inBatch++;
                    }

                    count += inBatch;
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return count;
    }

    private static async Task<(int Slot, ImdbDatasetState State)?> ReadStateAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = StateSql;
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                return (reader.GetInt32(0), new ImdbDatasetState(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)), reader.GetInt64(2)));
            }
        }
    }

    private static async Task ClearSlotAsync(SqliteConnection connection, int slot, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            if (slot == 0)
            {
                command.CommandText = DeleteSlot0Sql;
            }
            else
            {
                command.CommandText = DeleteSlot1Sql;
            }

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start could not read a rating from the IMDb ratings file; the item is enriched without it")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
