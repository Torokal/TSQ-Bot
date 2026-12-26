using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ToroSquad.Bot;
using ToroSquad.Infrastructure.Persistence;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// The <c>UpdatesNotices</c> migration on a copy of the schema before it, with rows of a running installation: one nullable
/// column is added to <c>updates_source_state</c> and one with a default to <c>updates_delivery</c>; everything else — other
/// tables, indexes and every stored value — is unchanged, the version before can still write both tables, and rolling back
/// restores the schema byte for byte.
/// </summary>
public sealed class UpdatesNoticesMigrationTests
{
    public const string Migration = "20261226124042_UpdatesNotices";

    private const string State = "updates_source_state";
    private const string Delivery = "updates_delivery";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_adds_two_columns_keeps_every_row_and_is_reversible()
    {
        var directory = Path.Combine(Path.GetTempPath(), "torosquad-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "upgrade.db");
        var options = new DbContextOptionsBuilder<ToroDbContext>()
            .UseSqlite(DatabaseMaintenance.ConnectionString(path), o => o.MigrationsAssembly(typeof(DesignTimeDbContextFactory).Assembly.GetName().Name))
            .ReplaceService<IModelCacheKeyFactory, ContributorModelCacheKeyFactory>()
            .Options;
        try
        {
            await using var db = new ToroDbContext(options, DesignTimeDbContextFactory.AllContributors());
            var migrator = db.GetService<IMigrator>();
            var all = db.Database.GetMigrations().ToList();
            var before = all[all.IndexOf(Migration) - 1];
            await migrator.MigrateAsync(before, Ct);
            var schema = await SchemaAsync(db);
            var states = await ColumnsAsync(db, State);
            var deliveries = await ColumnsAsync(db, Delivery);
            states.Should().NotContain("ProviderState");
            deliveries.Should().NotContain("PlanCard");

            // One state row per game and one card as a running bot has them, whatever columns the tables have.
            foreach (var game in new[] { "cs2", "wow-forever" })
                await InsertAsync(db, State, game);
            await InsertAsync(db, Delivery, "cs2");
            var stateRows = await RowsAsync(db, State, states);
            var deliveryRows = await RowsAsync(db, Delivery, deliveries);

            await migrator.MigrateAsync(Migration, Ct);
            (await ColumnsAsync(db, State)).Should().Equal([.. states, "ProviderState"]);
            (await ColumnsAsync(db, Delivery)).Should().Equal([.. deliveries, "PlanCard"]);
            (await RowsAsync(db, State, states)).Should().Equal(stateRows, "no stored value changes");
            (await RowsAsync(db, Delivery, deliveries)).Should().Equal(deliveryRows, "no stored value changes");
            (await RowsAsync(db, State, ["ProviderState"])).Should().Equal("∅", "∅");
            (await RowsAsync(db, Delivery, ["PlanCard"])).Should().Equal("0");
            (await SchemaAsync(db)).Where(o => o.Name is not (State or Delivery)).Should().Equal(schema.Where(o => o.Name is not (State or Delivery)));

            await db.Database.MigrateAsync(Ct);
            db.Database.HasPendingModelChanges().Should().BeFalse();

            // The version before does not know the columns: taking the code back alone keeps working.
            await InsertAsync(db, Delivery, "deadlock", deliveries);
            (await RowsAsync(db, Delivery, ["PlanCard"])).Should().Equal("0", "0");
            await ExecuteAsync(db, $"DELETE FROM {Delivery} WHERE GameKey = 'deadlock';");

            await ExecuteAsync(db, $"UPDATE {State} SET ProviderState = '{{}}';");
            await ExecuteAsync(db, $"UPDATE {Delivery} SET PlanCard = 2;");
            await migrator.MigrateAsync(before, Ct);
            (await SchemaAsync(db)).Should().Equal(schema, "rolling back restores the schema");
            (await RowsAsync(db, State, states)).Should().Equal(stateRows);
            (await RowsAsync(db, Delivery, deliveries)).Should().Equal(deliveryRows);
        }
        finally
        {
            using (var connection = new SqliteConnection(DatabaseMaintenance.ConnectionString(path)))
                SqliteConnection.ClearPool(connection);
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed record SchemaObject(string Type, string Name, string? Sql);

    private static Task<List<SchemaObject>> SchemaAsync(ToroDbContext db) =>
        db.Database.SqlQueryRaw<SchemaObject>("SELECT type AS Type, name AS Name, sql AS Sql FROM sqlite_master WHERE name NOT LIKE '__EF%' AND name NOT LIKE 'sqlite_autoindex___EF%' ORDER BY type, name").ToListAsync(Ct);

    private static Task<List<string>> ColumnsAsync(ToroDbContext db, string table) =>
        db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info({0}) ORDER BY cid", table).ToListAsync(Ct);

    /// <summary>A row with a value in every required column (of <paramref name="columns"/>, when given).</summary>
    private static async Task InsertAsync(ToroDbContext db, string table, string game, IReadOnlyList<string>? columns = null)
    {
        var required = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info({0}) WHERE \"notnull\" = 1 ORDER BY cid", table).ToListAsync(Ct);
        required = required.Where(c => columns?.Contains(c) != false).ToList();
        await ExecuteAsync(db, $"INSERT INTO {table} ({string.Join(", ", required)}) VALUES ({string.Join(", ", required.Select(c => c switch { "Provider" => "'steam'", "GameKey" => "'" + game + "'", "ProviderGameId" or "ExternalId" => "'1'", "Kind" => "'k'", _ => "3" }))});");
    }

    private static async Task<List<string>> RowsAsync(ToroDbContext db, string table, IReadOnlyList<string> columns)
    {
        var rows = new List<string>();
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {string.Join(", ", columns.Select(c => $"IFNULL(\"{c}\", '∅')"))} FROM {table} ORDER BY GameKey";
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i))));
        return rows;
    }

    private static async Task ExecuteAsync(ToroDbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync(Ct);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }
}
