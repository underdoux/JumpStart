using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// Keeps organization plans in SQLite (migration 7) so that a plan prepared for approval survives a restart. A plan
/// read back is still only a proposal: the executor revalidates every path and the file's size and modification
/// time before anything moves. A plan that cannot be read, for example one written by another build, is dropped.
/// </summary>
public sealed partial class SqlitePlanStore : IPlanStore
{
    /// <summary>The first schema version that has the plan tables.</summary>
    public const int RequiredSchemaVersion = 7;

    private const string LoadSql = "SELECT id, plan_json FROM organization_plans ORDER BY created_at DESC LIMIT $max;";

    private const string SaveSql =
        """
        INSERT INTO organization_plans (id, created_at, plan_json) VALUES ($id, $createdAt, $json)
        ON CONFLICT (id) DO UPDATE SET created_at = excluded.created_at, plan_json = excluded.plan_json;
        """;

    private const string DeleteSql = "DELETE FROM organization_plans WHERE id = $id;";

    private const string PruneSql =
        """
        DELETE FROM organization_plans
        WHERE id NOT IN (SELECT id FROM organization_plans ORDER BY created_at DESC LIMIT $keep);
        """;

    private const string GetStateSql = "SELECT state_json FROM organizer_review_state WHERE state_key = $key;";

    private const string SaveStateSql =
        """
        INSERT INTO organizer_review_state (state_key, state_json, updated_at) VALUES ($key, $json, $now)
        ON CONFLICT (state_key) DO UPDATE SET state_json = excluded.state_json, updated_at = excluded.updated_at;
        """;

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IJumpStartDatabase _database;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqlitePlanStore> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlitePlanStore"/> class.
    /// </summary>
    /// <param name="database">The plugin database.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    public SqlitePlanStore(IJumpStartDatabase database, TimeProvider timeProvider, ILogger<SqlitePlanStore> logger)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public bool IsAvailable => _database.SchemaVersion >= RequiredSchemaVersion;

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationPlan>> LoadPlansAsync(int maxPlans, CancellationToken cancellationToken)
    {
        if (!IsAvailable || maxPlans <= 0)
        {
            return [];
        }

        var plans = new List<OrganizationPlan>();
        var unreadable = new List<string>();
        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = LoadSql;
                    command.Parameters.AddWithValue("$max", maxPlans);
                    var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            var id = reader.GetString(0);
                            try
                            {
                                plans.Add(Deserialize(reader.GetString(1)));
                            }
                            catch (JsonException ex)
                            {
                                LogUnreadablePlan(_logger, ex, id);
                                unreadable.Add(id);
                            }
                        }
                    }
                }

                foreach (var id in unreadable)
                {
                    await ExecuteAsync(connection, DeleteSql, cancellationToken, ("$id", id)).ConfigureAwait(false);
                }
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
        }

        return plans;
    }

    /// <inheritdoc />
    public async Task SavePlanAsync(OrganizationPlan plan, int keepNewest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepNewest, 1);
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                await ExecuteAsync(
                    connection,
                    SaveSql,
                    cancellationToken,
                    ("$id", plan.Id.ToString("D")),
                    ("$createdAt", plan.CreatedAt.ToUnixTimeMilliseconds()),
                    ("$json", Serialize(plan))).ConfigureAwait(false);
                await ExecuteAsync(connection, PruneSql, cancellationToken, ("$keep", keepNewest)).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetReviewStateAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (!IsAvailable)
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
                    command.CommandText = GetStateSql;
                    command.Parameters.AddWithValue("$key", key);
                    return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
                }
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SaveReviewStateAsync(string key, string stateJson, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(stateJson);
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                await ExecuteAsync(
                    connection,
                    SaveStateSql,
                    cancellationToken,
                    ("$key", key),
                    ("$json", stateJson),
                    ("$now", _timeProvider.GetUtcNow().ToUnixTimeSeconds())).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
        }
    }

    /// <summary>Turns a plan into the JSON this store keeps.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The JSON.</returns>
    internal static string Serialize(OrganizationPlan plan) => JsonSerializer.Serialize(plan, _json);

    /// <summary>Reads a plan from the JSON this store keeps.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="JsonException">The JSON is not a plan.</exception>
    internal static OrganizationPlan Deserialize(string json)
        => JsonSerializer.Deserialize<OrganizationPlan>(json, _json) ?? throw new JsonException("The stored plan is empty.");

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only constant SQL is passed; values are always bound as parameters.")]
    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stored organization plan {PlanId} could not be read and was removed; make a new plan to see its items")]
    private static partial void LogUnreadablePlan(ILogger logger, Exception exception, string planId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Organization plans could not be read or saved in the Jump Start database; plans are kept in memory until the next restart")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception);
}
