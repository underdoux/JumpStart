namespace JumpStart.Storage;

/// <summary>
/// One forward-only schema change. Versions start at 1 and increase by exactly 1.
/// </summary>
/// <param name="Version">The schema version this migration produces.</param>
/// <param name="Name">A short description for logs.</param>
/// <param name="Sql">The SQL to run inside the migration transaction.</param>
internal sealed record SchemaMigration(int Version, string Name, string Sql);
