using System.Collections.Generic;

namespace JumpStart.Storage;

/// <summary>
/// The ordered list of schema migrations shipped with the plugin.
/// Tables are added by the phase that first needs them (for example the operation journal in Phase 6);
/// a released migration is never edited, only followed by a new one.
/// </summary>
internal static class SchemaMigrations
{
    /// <summary>Gets all migrations in version order.</summary>
    public static IReadOnlyList<SchemaMigration> All { get; } = [];
}
