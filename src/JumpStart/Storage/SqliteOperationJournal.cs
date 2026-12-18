using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using Microsoft.Data.Sqlite;

namespace JumpStart.Storage;

/// <summary>SQLite write-ahead journal for filesystem operations.</summary>
public sealed class SqliteOperationJournal : IOperationJournal
{
    private const int MaxHistoryLimit = 200;

    // Merges into a user's journaled watch data so it only gains history (see SaveUserDataSnapshotAsync).
    private const string MergeUserDataSql =
        """
        INSERT INTO operation_user_data (operation_id, user_id, played, play_count, position_ticks, is_favorite, rating, last_played_ticks)
        VALUES ($id, $user, $played, $count, $position, $favorite, $rating, $lastPlayed)
        ON CONFLICT (operation_id, user_id) DO UPDATE SET
            played = max(played, excluded.played),
            play_count = max(play_count, excluded.play_count),
            position_ticks = CASE WHEN excluded.position_ticks > 0 THEN excluded.position_ticks ELSE position_ticks END,
            is_favorite = max(is_favorite, excluded.is_favorite),
            rating = coalesce(excluded.rating, rating),
            last_played_ticks = CASE
                WHEN last_played_ticks IS NULL OR excluded.last_played_ticks > last_played_ticks THEN coalesce(excluded.last_played_ticks, last_played_ticks)
                ELSE last_played_ticks
            END;
        """;

    private readonly IJumpStartDatabase _database;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the <see cref="SqliteOperationJournal"/> class.</summary>
    /// <param name="database">The initialized Jump Start database.</param>
    /// <param name="timeProvider">The clock used for journal timestamps.</param>
    public SqliteOperationJournal(IJumpStartDatabase database, TimeProvider timeProvider)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <inheritdoc />
    public async Task BeginAsync(Guid operationId, OperationRoots roots, IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roots.Source);
        ArgumentException.ThrowIfNullOrWhiteSpace(roots.Destination);
        ArgumentNullException.ThrowIfNull(steps);
        var now = Now();
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var transactionDisposal = transaction.ConfigureAwait(false);
        _ = await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO operations (operation_id, root_path, destination_root_path, state, created_at, updated_at, error_message) VALUES ($id, $root, $destinationRoot, $state, $created, $updated, NULL);",
            cancellationToken,
            ("$id", operationId.ToString("N")),
            ("$root", roots.Source),
            ("$destinationRoot", roots.IsCrossRoot ? roots.Destination : DBNull.Value),
            ("$state", OperationState.Executing.ToString()),
            ("$created", now),
            ("$updated", now)).ConfigureAwait(false);

        for (var sequence = 0; sequence < steps.Count; sequence++)
        {
            var step = steps[sequence];
            _ = await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO operation_steps (operation_id, sequence, kind, source_path, destination_path, state) VALUES ($id, $sequence, $kind, $source, $destination, $state);",
                cancellationToken,
                ("$id", operationId.ToString("N")),
                ("$sequence", sequence),
                ("$kind", step.Kind.ToString()),
                ("$source", (object?)step.SourcePath ?? DBNull.Value),
                ("$destination", step.DestinationPath),
                ("$state", OperationStepState.Pending.ToString())).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpdateStepAsync(Guid operationId, int sequence, OperationStepState state, long? size, long? lastWriteTicks, string? sha256, bool sourceRetained, bool directoryCreated, CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var changed = await ExecuteAsync(
            connection,
            null,
            "UPDATE operation_steps SET state = $state, source_size = $size, source_last_write_ticks = $ticks, sha256 = $hash, source_retained = $retained, directory_created = $created WHERE operation_id = $id AND sequence = $sequence;",
            cancellationToken,
            ("$state", state.ToString()),
            ("$size", DbValue(size)),
            ("$ticks", DbValue(lastWriteTicks)),
            ("$hash", DbValue(sha256)),
            ("$retained", sourceRetained ? 1 : 0),
            ("$created", directoryCreated ? 1 : 0),
            ("$id", operationId.ToString("N")),
            ("$sequence", sequence)).ConfigureAwait(false);
        EnsureOneRowChanged(changed);
    }

    /// <inheritdoc />
    public async Task UpdateOperationAsync(Guid operationId, OperationState state, string? errorMessage, CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var changed = await ExecuteAsync(
            connection,
            null,
            "UPDATE operations SET state = $state, updated_at = $updated, error_message = $error WHERE operation_id = $id;",
            cancellationToken,
            ("$state", state.ToString()),
            ("$updated", Now()),
            ("$error", DbValue(Limit(errorMessage))),
            ("$id", operationId.ToString("N"))).ConfigureAwait(false);
        EnsureOneRowChanged(changed);
    }

    /// <inheritdoc />
    public async Task SetUserDataRestorePathAsync(Guid operationId, string? path, CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var changed = await ExecuteAsync(
            connection,
            null,
            "UPDATE operations SET user_data_restore_path = $path, updated_at = $updated WHERE operation_id = $id;",
            cancellationToken,
            ("$path", DbValue(path)),
            ("$updated", Now()),
            ("$id", operationId.ToString("N"))).ConfigureAwait(false);
        EnsureOneRowChanged(changed);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetUserDataRestoreIdsAsync(CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var command = connection.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = "SELECT operation_id FROM operations WHERE user_data_restore_path IS NOT NULL ORDER BY created_at;";
        return await ReadOperationIdsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<JournaledOperation?> GetAsync(Guid operationId, CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        string root;
        string? destinationRoot;
        string? restorePath;
        OperationState operationState;
        DateTimeOffset created;
        DateTimeOffset updated;
        string? error;
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = "SELECT root_path, state, created_at, updated_at, error_message, destination_root_path, user_data_restore_path FROM operations WHERE operation_id = $id;";
            command.Parameters.AddWithValue("$id", operationId.ToString("N"));
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                root = reader.GetString(0);
                operationState = Parse<OperationState>(reader.GetString(1));
                created = ParseTimestamp(reader.GetString(2));
                updated = ParseTimestamp(reader.GetString(3));
                error = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4);
                destinationRoot = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5);
                restorePath = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6);
            }
        }

        var steps = new List<JournaledOperationStep>();
        command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = "SELECT sequence, kind, source_path, destination_path, state, source_size, source_last_write_ticks, sha256, source_retained, directory_created FROM operation_steps WHERE operation_id = $id ORDER BY sequence;";
            command.Parameters.AddWithValue("$id", operationId.ToString("N"));
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    steps.Add(new JournaledOperationStep
                    {
                        Sequence = reader.GetInt32(0),
                        Kind = Parse<PlanStepKind>(reader.GetString(1)),
                        SourcePath = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2),
                        DestinationPath = reader.GetString(3),
                        State = Parse<OperationStepState>(reader.GetString(4)),
                        SourceSize = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(5),
                        SourceLastWriteTicks = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(6),
                        Sha256 = await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(7),
                        SourceRetained = reader.GetInt32(8) != 0,
                        DirectoryCreated = reader.GetInt32(9) != 0,
                    });
                }
            }
        }

        var userData = new List<UserDataSnapshot>();
        command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = "SELECT user_id, played, play_count, position_ticks, is_favorite, rating, last_played_ticks FROM operation_user_data WHERE operation_id = $id ORDER BY user_id;";
            command.Parameters.AddWithValue("$id", operationId.ToString("N"));
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    userData.Add(new UserDataSnapshot
                    {
                        UserId = Guid.ParseExact(reader.GetString(0), "N"),
                        Played = reader.GetInt32(1) != 0,
                        PlayCount = reader.GetInt32(2),
                        PlaybackPositionTicks = reader.GetInt64(3),
                        IsFavorite = reader.GetInt32(4) != 0,
                        Rating = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetDouble(5),
                        LastPlayedDate = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : new DateTime(reader.GetInt64(6), DateTimeKind.Utc),
                    });
                }
            }
        }

        return new JournaledOperation
        {
            Id = operationId,
            RootPath = root,
            DestinationRootPath = destinationRoot,
            State = operationState,
            CreatedAt = created,
            UpdatedAt = updated,
            ErrorMessage = error,
            Steps = steps,
            UserData = userData,
            UserDataRestorePath = restorePath,
        };
    }

    /// <inheritdoc />
    public async Task SaveUserDataSnapshotAsync(Guid operationId, IReadOnlyList<UserDataSnapshot> userData, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userData);
        if (userData.Count == 0)
        {
            return;
        }

        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var transactionDisposal = transaction.ConfigureAwait(false);
        foreach (var snapshot in userData)
        {
            _ = await ExecuteAsync(
                connection,
                transaction,
                MergeUserDataSql,
                cancellationToken,
                ("$id", operationId.ToString("N")),
                ("$user", snapshot.UserId.ToString("N")),
                ("$played", snapshot.Played ? 1 : 0),
                ("$count", snapshot.PlayCount),
                ("$position", snapshot.PlaybackPositionTicks),
                ("$favorite", snapshot.IsFavorite ? 1 : 0),
                ("$rating", snapshot.Rating.HasValue ? (object)snapshot.Rating.Value : DBNull.Value),
                ("$lastPlayed", snapshot.LastPlayedDate is { } lastPlayed ? (object)lastPlayed.ToUniversalTime().Ticks : DBNull.Value)).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetInProgressIdsAsync(CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var command = connection.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = "SELECT operation_id FROM operations WHERE state IN ($executing, $rollingBack) ORDER BY created_at;";
        command.Parameters.AddWithValue("$executing", OperationState.Executing.ToString());
        command.Parameters.AddWithValue("$rollingBack", OperationState.RollingBack.ToString());
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using var readerDisposal = reader.ConfigureAwait(false);
        var operationIds = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParseExact(reader.GetString(0), "N", out var operationId))
            {
                throw new InvalidOperationException("The operation journal contains an invalid operation identifier.");
            }

            operationIds.Add(operationId);
        }

        return operationIds;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetSyncPendingIdsAsync(CancellationToken cancellationToken)
    {
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var command = connection.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = "SELECT operation_id FROM operations WHERE state = $state ORDER BY created_at;";
        command.Parameters.AddWithValue("$state", OperationState.SyncPending.ToString());
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using var readerDisposal = reader.ConfigureAwait(false);
        var operationIds = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParseExact(reader.GetString(0), "N", out var operationId))
            {
                throw new InvalidOperationException("The operation journal contains an invalid operation identifier.");
            }

            operationIds.Add(operationId);
        }

        return operationIds;
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "All SQL strings are compile-time constants in this internal implementation.")]
    public async Task<IReadOnlyList<OperationHistoryEntry>> GetHistoryAsync(OperationHistoryQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(query.Limit, 1, MaxHistoryLimit);
        var offset = Math.Max(query.Offset, 0);
        var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var connectionDisposal = connection.ConfigureAwait(false);
        var command = connection.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText =
            """
            SELECT o.operation_id, o.root_path, o.state, o.created_at, o.updated_at, o.error_message,
                   (SELECT COUNT(*) FROM operation_steps s WHERE s.operation_id = o.operation_id) AS step_count,
                   (SELECT COUNT(*) FROM operation_steps s WHERE s.operation_id = o.operation_id AND s.state IN ($done, $reverted)) AS finished_step_count,
                   o.destination_root_path,
                   (SELECT s.destination_path FROM operation_steps s WHERE s.operation_id = o.operation_id AND s.kind = $moveFile ORDER BY s.sequence LIMIT 1) AS primary_destination
            FROM operations o
            ORDER BY o.created_at DESC, o.operation_id DESC
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$done", OperationStepState.Done.ToString());
        command.Parameters.AddWithValue("$reverted", OperationStepState.Reverted.ToString());
        command.Parameters.AddWithValue("$moveFile", PlanStepKind.MoveFile.ToString());
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using var readerDisposal = reader.ConfigureAwait(false);
        var entries = new List<OperationHistoryEntry>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParseExact(reader.GetString(0), "N", out var operationId))
            {
                throw new InvalidOperationException("The operation journal contains an invalid operation identifier.");
            }

            entries.Add(new OperationHistoryEntry
            {
                Id = operationId,
                RootPath = reader.GetString(1),
                DestinationRootPath = await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(8),
                State = Parse<OperationState>(reader.GetString(2)),
                CreatedAt = ParseTimestamp(reader.GetString(3)),
                UpdatedAt = ParseTimestamp(reader.GetString(4)),
                ErrorMessage = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5),
                StepCount = reader.GetInt64(6) > int.MaxValue ? int.MaxValue : (int)reader.GetInt64(6),
                FinishedStepCount = reader.GetInt64(7) > int.MaxValue ? int.MaxValue : (int)reader.GetInt64(7),
                PrimaryDestinationPath = await reader.IsDBNullAsync(9, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(9),
            });
        }

        return entries;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "All SQL strings are compile-time constants in this internal implementation.")]
    private static async Task<int> ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<Guid>> ReadOperationIdsAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using var readerDisposal = reader.ConfigureAwait(false);
        var operationIds = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParseExact(reader.GetString(0), "N", out var operationId))
            {
                throw new InvalidOperationException("The operation journal contains an invalid operation identifier.");
            }

            operationIds.Add(operationId);
        }

        return operationIds;
    }

    private static object DbValue(long? value) => value.HasValue ? value.Value : DBNull.Value;

    private static object DbValue(string? value) => value is null ? DBNull.Value : value;

    private static void EnsureOneRowChanged(int changed)
    {
        if (changed != 1)
        {
            throw new InvalidOperationException("The operation journal row was not found.");
        }
    }

    private static T Parse<T>(string value)
        where T : struct, Enum
        => Enum.TryParse<T>(value, ignoreCase: false, out var parsed) ? parsed : throw new InvalidOperationException("The operation journal contains an unknown enum value.");

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string? Limit(string? value)
        => value is null ? null : value.Length <= 500 ? value : value[..500];

    private string Now() => _timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
}
