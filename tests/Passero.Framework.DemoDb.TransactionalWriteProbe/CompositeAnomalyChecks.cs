using System.ComponentModel.DataAnnotations;
using System.Data;
using Dapper.Contrib.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Passero.Framework.Base;

/// <summary>
/// Verifiche anomalie: solo #temp in tempdb e rollback obbligatorio.
/// Mai eseguito Commit e nessuna modifica alle tabelle permanenti di pubs.
/// </summary>
internal static class CompositeAnomalyChecks
{
    private const string CompositeTableSql = """
        CREATE TABLE #PasseroCompositeWriteProbe (
          KeyA nvarchar(40) NOT NULL,
          KeyB nvarchar(40) NOT NULL,
          Payload nvarchar(100) NOT NULL,
          CONSTRAINT PK_PasseroCompositeWriteProbe PRIMARY KEY (KeyA, KeyB)
        )
        """;

    private const string VersionedTableSql = """
        CREATE TABLE #PasseroConcurrencyProbe (
          KeyA nvarchar(40) NOT NULL,
          KeyB nvarchar(40) NOT NULL,
          Payload nvarchar(100) NOT NULL,
          Version rowversion NOT NULL,
          CONSTRAINT PK_PasseroConcurrencyProbe PRIMARY KEY (KeyA, KeyB)
        )
        """;

    public static async Task<int> RunAsync(string connectionString)
    {
        int passed = 0;
        await DapperDuplicateAndRollback(connectionString);
        passed++;
        Console.WriteLine("PASS Dapper duplicate composite key rejected (2627/2601)");
        passed++;
        Console.WriteLine("PASS Dapper rollback after constraint error");

        await EfCoreDuplicateAndRollback(connectionString);
        passed++;
        Console.WriteLine("PASS EF Core duplicate composite key rejected (2627/2601)");
        passed++;
        Console.WriteLine("PASS EF Core rollback after constraint error");

        await EfCoreStaleRowversion(connectionString);
        passed++;
        Console.WriteLine("PASS EF Core optimistic concurrency detects stale rowversion");
        passed++;
        Console.WriteLine("PASS EF Core rollback after concurrency conflict");

        Console.WriteLine($"TEMP COMPOSITE ANOMALY PROBE: Passed={passed}; Failed=0");
        return passed;
    }

    private static async Task DapperDuplicateAndRollback(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using var db = new DapperDbContext(connection, ownsConnection: false);
        db.BeginTransaction();
        try
        {
            await Exec(connection, db.CurrentTransaction, CompositeTableSql);
            db.Add(new TempCompositeRow { KeyA = "A", KeyB = "B", Payload = "original" });
            // Mostra che la chiave è la coppia, non una singola componente.
            db.Add(new TempCompositeRow { KeyA = "A", KeyB = "C", Payload = "other" });
            if (await Count(connection, db.CurrentTransaction, "#PasseroCompositeWriteProbe") != 2)
                throw new InvalidOperationException("Composite keys must allow different second components.");

            SqlException? duplicate = null;
            try
            {
                db.Add(new TempCompositeRow { KeyA = "A", KeyB = "B", Payload = "duplicate" });
            }
            catch (SqlException error)
            {
                duplicate = error;
            }

            if (duplicate == null || (duplicate.Number != 2627 && duplicate.Number != 2601))
                throw new InvalidOperationException("Dapper did not report SQL uniqueness violation.");

            if (await Count(connection, db.CurrentTransaction, "#PasseroCompositeWriteProbe") != 2)
                throw new InvalidOperationException("Duplicate attempt modified existing rows.");
        }
        finally
        {
            db.RollbackTransaction();
        }
        await AssertTempTableRemoved(connection, "#PasseroCompositeWriteProbe");
    }

    private static async Task EfCoreDuplicateAndRollback(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection, new[] { typeof(TempCompositeRow) });
        db.BeginTransaction();
        try
        {
            await Exec(connection, db.CurrentTransaction, CompositeTableSql);
            await Exec(connection, db.CurrentTransaction,
                "INSERT INTO #PasseroCompositeWriteProbe (KeyA,KeyB,Payload) VALUES ('A','B','original')");

            db.Add(new TempCompositeRow { KeyA = "A", KeyB = "B", Payload = "duplicate" });
            DbUpdateException? duplicate = null;
            try
            {
                db.SaveChanges();
            }
            catch (DbUpdateException error)
            {
                duplicate = error;
            }
            if (duplicate?.InnerException is not SqlException sql
                || (sql.Number != 2627 && sql.Number != 2601))
                throw new InvalidOperationException("EF Core did not wrap SQL uniqueness violation.");

            if (await Count(connection, db.CurrentTransaction, "#PasseroCompositeWriteProbe") != 1)
                throw new InvalidOperationException("EF duplicate attempt modified existing data.");
        }
        finally
        {
            db.RollbackTransaction();
        }
        await AssertTempTableRemoved(connection, "#PasseroCompositeWriteProbe");
    }

    private static async Task EfCoreStaleRowversion(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection, new[] { typeof(TempConcurrencyRow) });
        db.BeginTransaction();
        try
        {
            await Exec(connection, db.CurrentTransaction, VersionedTableSql);
            await Exec(connection, db.CurrentTransaction,
                "INSERT INTO #PasseroConcurrencyProbe (KeyA,KeyB,Payload) VALUES ('A','B','initial')");

            var ef = db.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>();
            var tracked = ef.Set<TempConcurrencyRow>().Single(x => x.KeyA == "A" && x.KeyB == "B");
            if (tracked.Version.Length != 8)
                throw new InvalidOperationException("SQL rowversion was not materialized.");

            // Simula uno scrittore concorrente con SQL diretto nella medesima
            // transazione: il token letto dal contesto EF diventa obsoleto.
            await Exec(connection, db.CurrentTransaction,
                "UPDATE #PasseroConcurrencyProbe SET Payload='changed externally' WHERE KeyA='A' AND KeyB='B'");

            tracked.Payload = "stale change";
            DbUpdateConcurrencyException? conflict = null;
            try
            {
                db.SaveChanges();
            }
            catch (DbUpdateConcurrencyException error)
            {
                conflict = error;
            }

            if (conflict == null)
                throw new InvalidOperationException("EF Core did not detect stale rowversion.");

            var payload = await ScalarString(connection, db.CurrentTransaction,
                "SELECT Payload FROM #PasseroConcurrencyProbe WHERE KeyA='A' AND KeyB='B'");
            if (payload != "changed externally")
                throw new InvalidOperationException("Conflicting update overwrote the current database value.");
        }
        finally
        {
            db.RollbackTransaction();
        }
        await AssertTempTableRemoved(connection, "#PasseroConcurrencyProbe");
    }

    private static async Task Exec(SqlConnection connection, IDbTransaction transaction, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = (SqlTransaction)transaction;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<int> Count(SqlConnection connection, IDbTransaction transaction, string table)
    {
        if (table != "#PasseroCompositeWriteProbe")
            throw new ArgumentOutOfRangeException(nameof(table));
        using var cmd = connection.CreateCommand();
        cmd.Transaction = (SqlTransaction)transaction;
        cmd.CommandText = "SELECT COUNT(*) FROM #PasseroCompositeWriteProbe";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<string?> ScalarString(SqlConnection connection, IDbTransaction transaction, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = (SqlTransaction)transaction;
        cmd.CommandText = sql;
        return (string?)await cmd.ExecuteScalarAsync();
    }

    private static async Task AssertTempTableRemoved(SqlConnection connection, string table)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT OBJECT_ID(@table)";
        cmd.Parameters.AddWithValue("@table", "tempdb.." + table);
        if (await cmd.ExecuteScalarAsync() != DBNull.Value)
            throw new InvalidOperationException("Rollback did not remove the transactional temporary table.");
    }
}

[Dapper.Contrib.Extensions.Table("#PasseroConcurrencyProbe")]
[System.ComponentModel.DataAnnotations.Schema.Table("#PasseroConcurrencyProbe")]
public sealed class TempConcurrencyRow
{
    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyA { get; set; } = "";

    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyB { get; set; } = "";

    public string Payload { get; set; } = "";

    [Timestamp]
    public byte[] Version { get; set; } = Array.Empty<byte>();
}
