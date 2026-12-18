using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.Storage;

public sealed class JumpStartDatabaseTests : IDisposable
{
    private static readonly SchemaMigration _m1 = new(1, "create a", "CREATE TABLE a (id INTEGER PRIMARY KEY);");
    private static readonly SchemaMigration _m2 = new(2, "create b", "CREATE TABLE b (id INTEGER PRIMARY KEY);");

    private readonly TempDirectory _temp = new();

    private string DbPath => _temp.Combine("data", "jumpstart.db");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Initialize_NewDatabase_WithoutMigrations_IsVersionZero()
    {
        using var db = Create();
        await db.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, db.SchemaVersion);
        Assert.True(File.Exists(DbPath));
    }

    [Fact]
    public async Task Initialize_AppliesMigrationsInOrder()
    {
        using var db = Create(_m1, _m2);
        await db.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, db.SchemaVersion);
        Assert.True(await TableExistsAsync(db, "a"));
        Assert.True(await TableExistsAsync(db, "b"));
    }

    [Fact]
    public async Task Initialize_Twice_DoesNotReapplyMigrations()
    {
        using (var first = Create(_m1, _m2))
        {
            await first.InitializeAsync(TestContext.Current.CancellationToken);
        }

        // CREATE TABLE without IF NOT EXISTS would fail if re-run.
        using var second = Create(_m1, _m2);
        await second.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, second.SchemaVersion);
    }

    [Fact]
    public async Task Initialize_WithPendingMigration_BacksUpExistingDatabaseFirst()
    {
        using (var v1 = Create(_m1))
        {
            await v1.InitializeAsync(TestContext.Current.CancellationToken);
        }

        using var v2 = Create(_m1, _m2);
        await v2.InitializeAsync(TestContext.Current.CancellationToken);

        var backup = DbPath + ".bak-v1";
        Assert.True(File.Exists(backup));
        using var backupDb = new JumpStartDatabase(backup, [_m1], NullLogger.Instance, TimeProvider.System);
        await backupDb.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, backupDb.SchemaVersion);
        Assert.False(await TableExistsAsync(backupDb, "b"));
    }

    [Fact]
    public async Task Initialize_UpgradesMetadataDatabaseToOperationJournalVersion()
    {
        using (var versionOne = new JumpStartDatabase(DbPath, SchemaMigrations.All.Take(1).ToArray(), NullLogger.Instance, TimeProvider.System))
        {
            await versionOne.InitializeAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, versionOne.SchemaVersion);
        }

        using var current = new JumpStartDatabase(DbPath, SchemaMigrations.All, NullLogger.Instance, TimeProvider.System);
        await current.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SchemaMigrations.All[^1].Version, current.SchemaVersion);
        Assert.True(File.Exists(DbPath + ".bak-v1"));
        Assert.True(await TableExistsAsync(current, "operations"));
        Assert.True(await TableExistsAsync(current, "operation_steps"));
        Assert.True(await TableExistsAsync(current, "operation_user_data"));
    }

    [Fact]
    public async Task Initialize_FailingMigration_RollsBackAndKeepsPreviousVersion()
    {
        var broken = new SchemaMigration(2, "broken", "CREATE TABLE b (id INTEGER); THIS IS NOT SQL;");
        using (var db = Create(_m1, broken))
        {
            await Assert.ThrowsAsync<SqliteException>(() => db.InitializeAsync(TestContext.Current.CancellationToken));
        }

        using var reopened = Create(_m1);
        await reopened.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, reopened.SchemaVersion);
        Assert.False(await TableExistsAsync(reopened, "b"));
    }

    [Fact]
    public async Task Initialize_CorruptFile_IsMovedAsideAndRecreated()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        await File.WriteAllBytesAsync(DbPath, Enumerable.Repeat((byte)0x5A, 8192).ToArray(), TestContext.Current.CancellationToken);

        using var db = Create(_m1);
        await db.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, db.SchemaVersion);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(DbPath)!, "jumpstart.db.corrupt-*"));
    }

    [Fact]
    public async Task Initialize_DatabaseFromNewerPlugin_IsRefused()
    {
        using (var newer = Create(_m1, _m2))
        {
            await newer.InitializeAsync(TestContext.Current.CancellationToken);
        }

        using var older = Create(_m1);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => older.InitializeAsync(TestContext.Current.CancellationToken));
        Assert.Contains("newer", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_RejectsGapsInMigrationNumbers()
    {
        Assert.Throws<ArgumentException>(() => Create(_m1, new SchemaMigration(3, "gap", "SELECT 1;")));
    }

    [Fact]
    public async Task OpenConnection_BeforeInitialize_Throws()
    {
        using var db = Create();
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.OpenConnectionAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenConnection_AppliesPragmas()
    {
        using var db = Create();
        await db.InitializeAsync(TestContext.Current.CancellationToken);

        await using var connection = await db.OpenConnectionAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1L, await ScalarAsync(connection, "PRAGMA foreign_keys;"));
        Assert.Equal("wal", await ScalarAsync(connection, "PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task ClearPool_LeavesConnectionsToOtherDatabasesWorking()
    {
        Directory.CreateDirectory(_temp.Combine("data"));
        var mine = _temp.Combine("data", "mine.db");
        var other = _temp.Combine("data", "other.db");
        await using var otherConnection = new SqliteConnection(JumpStartDatabase.ConnectionString(other, pooling: true));
        await otherConnection.OpenAsync(TestContext.Current.CancellationToken);
        await using (var mineConnection = new SqliteConnection(JumpStartDatabase.ConnectionString(mine, pooling: true)))
        {
            await mineConnection.OpenAsync(TestContext.Current.CancellationToken);
        }

        JumpStartDatabase.ClearPool(mine);
        File.Delete(mine);

        Assert.Equal(1L, await ScalarAsync(otherConnection, "SELECT 1;"));
        Assert.False(File.Exists(mine));
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<bool> TableExistsAsync(JumpStartDatabase db, string table)
    {
        await using var connection = await db.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))! == 1;
    }

    private JumpStartDatabase Create(params SchemaMigration[] migrations)
        => new(DbPath, migrations, NullLogger.Instance, TimeProvider.System);
}
