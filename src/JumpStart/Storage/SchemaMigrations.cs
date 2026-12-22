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

    private const string OperationJournalSql =
        """
        CREATE TABLE operations (
            operation_id TEXT PRIMARY KEY,
            root_path TEXT NOT NULL,
            state TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            error_message TEXT
        );

        CREATE TABLE operation_steps (
            operation_id TEXT NOT NULL REFERENCES operations(operation_id) ON DELETE CASCADE,
            sequence INTEGER NOT NULL,
            kind TEXT NOT NULL,
            source_path TEXT,
            destination_path TEXT NOT NULL,
            state TEXT NOT NULL,
            source_size INTEGER,
            source_last_write_ticks INTEGER,
            sha256 TEXT,
            source_retained INTEGER NOT NULL DEFAULT 0,
            directory_created INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (operation_id, sequence)
        );
        CREATE INDEX ix_operations_created ON operations(created_at);
        CREATE INDEX ix_operation_steps_state ON operation_steps(operation_id, state);
        """;

    private const string OperationUserDataSql =
        """
        CREATE TABLE operation_user_data (
            operation_id TEXT NOT NULL REFERENCES operations(operation_id) ON DELETE CASCADE,
            user_id TEXT NOT NULL,
            played INTEGER NOT NULL,
            play_count INTEGER NOT NULL,
            position_ticks INTEGER NOT NULL,
            is_favorite INTEGER NOT NULL,
            rating REAL,
            last_played_ticks INTEGER,
            PRIMARY KEY (operation_id, user_id)
        );
        """;

    // NULL means the destination root equals root_path (every operation journaled before this migration).
    private const string OperationDestinationRootSql = "ALTER TABLE operations ADD COLUMN destination_root_path TEXT;";

    // NULL means no watch-data restore is owed. Otherwise the path whose Jellyfin item still has to receive the journaled
    // watch data (set by crash recovery or a rollback whose restore did not finish).
    private const string OperationUserDataRestoreSql = "ALTER TABLE operations ADD COLUMN user_data_restore_path TEXT;";

    // Plans prepared for approval, kept so that a restart does not lose them (newest 16, as in memory). plan_json is
    // the whole plan; a row that a later build cannot read is dropped. organizer_review_state holds what automatic
    // mode knows about its newest prepared plans, as JSON, under keys such as "inbox".
    private const string OrganizationPlansSql =
        """
        CREATE TABLE organization_plans (
            id         TEXT    NOT NULL PRIMARY KEY,
            created_at INTEGER NOT NULL,
            plan_json  TEXT    NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX ix_organization_plans_created_at ON organization_plans (created_at);

        CREATE TABLE organizer_review_state (
            state_key  TEXT    NOT NULL PRIMARY KEY,
            state_json TEXT    NOT NULL,
            updated_at INTEGER NOT NULL
        ) WITHOUT ROWID;
        """;

    // Two slots: an import fills the slot not in use and then points imdb_dataset_state at it, so readers never see a
    // half-imported file. No state row means no file was imported.
    private const string ImdbDatasetSql =
        """
        CREATE TABLE imdb_ratings_0 (
            title_id TEXT    NOT NULL PRIMARY KEY,
            rating   REAL    NOT NULL,
            votes    INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE imdb_ratings_1 (
            title_id TEXT    NOT NULL PRIMARY KEY,
            rating   REAL    NOT NULL,
            votes    INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE imdb_dataset_state (
            id          INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
            active_slot INTEGER NOT NULL CHECK (active_slot IN (0, 1)),
            imported_at INTEGER NOT NULL,
            title_count INTEGER NOT NULL
        );
        """;

    /// <summary>Gets all migrations in version order.</summary>
    public static IReadOnlyList<SchemaMigration> All { get; } =
    [
        new SchemaMigration(
            1,
            "Metadata engine: provider cache, ratings, provenance, identifications",
            MetadataEngineSql),
        new SchemaMigration(2, "Media organizer: operation journal", OperationJournalSql),
        new SchemaMigration(3, "Media organizer: watched-state snapshots", OperationUserDataSql),
        new SchemaMigration(4, "Media organizer: destination root for inbox moves", OperationDestinationRootSql),
        new SchemaMigration(5, "Metadata engine: IMDb ratings file", ImdbDatasetSql),
        new SchemaMigration(6, "Media organizer: watch data still to restore", OperationUserDataRestoreSql),
        new SchemaMigration(7, "Media organizer: plans kept across a restart", OrganizationPlansSql),
    ];
}
