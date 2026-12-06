using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// Stores ratings, provenance and identification outcomes in SQLite. Failures are logged and swallowed:
/// losing this bookkeeping must never stop Jellyfin from receiving metadata.
/// </summary>
public sealed partial class SqliteEnrichmentStore : IEnrichmentStore
{
    private const string UpsertIdentificationSql =
        """
        INSERT INTO identifications (lookup_key, kind, query_title, query_year, matched, subject, confidence, candidates, updated_at)
        VALUES ($key, $kind, $title, $year, $matched, $subject, $confidence, $candidates, $now)
        ON CONFLICT (lookup_key) DO UPDATE SET
            kind = excluded.kind, query_title = excluded.query_title, query_year = excluded.query_year, matched = excluded.matched,
            subject = excluded.subject, confidence = excluded.confidence, candidates = excluded.candidates, updated_at = excluded.updated_at;
        """;

    private static readonly JsonSerializerOptions _json = new() { WriteIndented = false };

    private readonly IJumpStartDatabase _database;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqliteEnrichmentStore> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteEnrichmentStore"/> class.
    /// </summary>
    /// <param name="database">Database.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    public SqliteEnrichmentStore(IJumpStartDatabase database, TimeProvider timeProvider, ILogger<SqliteEnrichmentStore> logger)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task SaveEnrichmentAsync(string subjectKey, IReadOnlyList<ProviderRating> ratings, IReadOnlyList<FieldProvenance> provenance, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectKey);
        ArgumentNullException.ThrowIfNull(ratings);
        ArgumentNullException.ThrowIfNull(provenance);
        if (_database.SchemaVersion < 1)
        {
            return;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    var now = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
                    await ExecuteAsync(connection, transaction, "DELETE FROM ratings WHERE subject = $subject; DELETE FROM provenance WHERE subject = $subject;", p => p.AddWithValue("$subject", subjectKey), cancellationToken).ConfigureAwait(false);

                    foreach (var rating in ratings)
                    {
                        await ExecuteAsync(
                            connection,
                            transaction,
                            "INSERT INTO ratings (subject, source, provider, score, max_score, votes, url, updated_at) VALUES ($subject, $source, $provider, $score, $max, $votes, $url, $now);",
                            p =>
                            {
                                p.AddWithValue("$subject", subjectKey);
                                p.AddWithValue("$source", rating.Source.ToString());
                                p.AddWithValue("$provider", rating.Provider.ToString());
                                p.AddWithValue("$score", rating.Score);
                                p.AddWithValue("$max", rating.MaxScore);
                                p.AddWithValue("$votes", (object?)rating.Votes ?? DBNull.Value);
                                p.AddWithValue("$url", (object?)rating.Url?.AbsoluteUri ?? DBNull.Value);
                                p.AddWithValue("$now", now);
                            },
                            cancellationToken).ConfigureAwait(false);
                    }

                    foreach (var entry in provenance)
                    {
                        await ExecuteAsync(
                            connection,
                            transaction,
                            "INSERT INTO provenance (subject, field, provider, value_hash, fetched_at) VALUES ($subject, $field, $provider, $hash, $now);",
                            p =>
                            {
                                p.AddWithValue("$subject", subjectKey);
                                p.AddWithValue("$field", entry.Field.ToString());
                                p.AddWithValue("$provider", entry.Source.ToString());
                                p.AddWithValue("$hash", entry.ValueHash);
                                p.AddWithValue("$now", now);
                            },
                            cancellationToken).ConfigureAwait(false);
                    }

                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
        }
    }

    /// <inheritdoc />
    public async Task SaveIdentificationAsync(IdentificationOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (_database.SchemaVersion < 1)
        {
            return;
        }

        var candidates = JsonSerializer.Serialize(
            outcome.Candidates.Select(c => new
            {
                c.Candidate.Source,
                Id = c.Candidate.ProviderItemId,
                c.Candidate.Title,
                c.Candidate.Year,
                Confidence = c.Confidence.Value,
                c.Signals,
            }),
            _json);

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                await ExecuteAsync(
                    connection,
                    null,
                    UpsertIdentificationSql,
                    p =>
                    {
                        p.AddWithValue("$key", outcome.LookupKey);
                        p.AddWithValue("$kind", outcome.Kind.ToString());
                        p.AddWithValue("$title", (object?)outcome.QueryTitle ?? DBNull.Value);
                        p.AddWithValue("$year", (object?)outcome.QueryYear ?? DBNull.Value);
                        p.AddWithValue("$matched", outcome.Matched ? 1 : 0);
                        p.AddWithValue("$subject", (object?)outcome.SubjectKey ?? DBNull.Value);
                        p.AddWithValue("$confidence", outcome.Confidence);
                        p.AddWithValue("$candidates", candidates);
                        p.AddWithValue("$now", _timeProvider.GetUtcNow().ToUnixTimeSeconds());
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
        }
    }

    /// <inheritdoc />
    public async Task<StoredEnrichment?> GetEnrichmentAsync(string subjectKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectKey);
        if (_database.SchemaVersion < 1)
        {
            return null;
        }

        try
        {
            var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var ratings = new List<ProviderRating>();
                var provenance = new List<FieldProvenance>();
                long updated = 0;

                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT source, provider, score, max_score, votes, url, updated_at FROM ratings WHERE subject = $subject ORDER BY source;";
                    command.Parameters.AddWithValue("$subject", subjectKey);
                    var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            if (!Enum.TryParse<RatingSource>(reader.GetString(0), out var source) || !Enum.TryParse<MetadataSource>(reader.GetString(1), out var provider))
                            {
                                continue;
                            }

                            ratings.Add(new ProviderRating(source, provider, reader.GetDouble(2), reader.GetDouble(3))
                            {
                                Votes = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(4),
                                Url = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : new Uri(reader.GetString(5)),
                            });
                            updated = Math.Max(updated, reader.GetInt64(6));
                        }
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT field, provider, value_hash, fetched_at FROM provenance WHERE subject = $subject ORDER BY field;";
                    command.Parameters.AddWithValue("$subject", subjectKey);
                    var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            if (Enum.TryParse<MetadataFieldKey>(reader.GetString(0), out var field) && Enum.TryParse<MetadataSource>(reader.GetString(1), out var provider))
                            {
                                provenance.Add(new FieldProvenance(field, provider, reader.GetString(2)));
                                updated = Math.Max(updated, reader.GetInt64(3));
                            }
                        }
                    }
                }

                return ratings.Count == 0 && provenance.Count == 0
                    ? null
                    : new StoredEnrichment(ratings, provenance, DateTimeOffset.FromUnixTimeSeconds(updated));
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFailed(_logger, ex);
            return null;
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only constant SQL is passed; values are always bound as parameters.")]
    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, Action<SqliteParameterCollection> bind, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        bind(command.Parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start could not store ratings or provenance; metadata is still returned to Jellyfin")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception);
}
