using System.Collections.Generic;

namespace JumpStart.Storage;

/// <summary>
/// The ordered list of schema migrations shipped with the plugin.
/// Tables are added by the phase that first needs them (for example the operation journal in Phase 6);
/// a released migration is never edited, only followed by a new one.
/// </summary>
internal static class SchemaMigrations
{
    private const string MetadataEngineSql =
        """
        CREATE TABLE provider_cache (
            provider    TEXT    NOT NULL,
            cache_key   TEXT    NOT NULL,
            payload     TEXT    NOT NULL,
            size        INTEGER NOT NULL,
            expires_at  INTEGER NOT NULL,
            last_access INTEGER NOT NULL,
            PRIMARY KEY (provider, cache_key)
        );
        CREATE INDEX ix_provider_cache_expires ON provider_cache (expires_at);
        CREATE INDEX ix_provider_cache_last_access ON provider_cache (last_access);

        CREATE TABLE ratings (
            subject    TEXT    NOT NULL,
            source     TEXT    NOT NULL,
            provider   TEXT    NOT NULL,
            score      REAL    NOT NULL,
            max_score  REAL    NOT NULL,
            votes      INTEGER,
            url        TEXT,
            updated_at INTEGER NOT NULL,
            PRIMARY KEY (subject, source)
        );

        CREATE TABLE provenance (
            subject    TEXT    NOT NULL,
            field      TEXT    NOT NULL,
            provider   TEXT    NOT NULL,
            value_hash TEXT    NOT NULL,
            fetched_at INTEGER NOT NULL,
            PRIMARY KEY (subject, field)
        );

        CREATE TABLE identifications (
            lookup_key  TEXT    PRIMARY KEY,
            kind        TEXT    NOT NULL,
            query_title TEXT,
            query_year  INTEGER,
            matched     INTEGER NOT NULL,
            subject     TEXT,
            confidence  INTEGER NOT NULL,
            candidates  TEXT    NOT NULL,
            updated_at  INTEGER NOT NULL
        );
        CREATE INDEX ix_identifications_matched ON identifications (matched, updated_at);
        """;

    /// <summary>Gets all migrations in version order.</summary>
    public static IReadOnlyList<SchemaMigration> All { get; } =
    [
        new SchemaMigration(
            1,
            "Metadata engine: provider cache, ratings, provenance, identifications",
            MetadataEngineSql),
    ];
}
