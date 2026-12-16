using System.Data;
using System.ComponentModel.DataAnnotations;
using Dapper.Contrib.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Passero.Framework.Base;

/// <summary>
/// Two genuinely independent SqlConnection objects with overlapping transactions.
/// Only a SQL Server global temporary table in tempdb is used; no permanent tables
/// or pubs rows are altered. A database-scoped application lock serializes CI runs.
/// </summary>
internal static class TwoConnectionConcurrencyChecks
{
    private const string TableName = "##PasseroConcurrentProbe";
    private const string LockResource = "Passero.Framework.Dev.CompositeConcurrency.Tempdb.v1";
    private const string CreateSql = """
        CREATE TABLE ##PasseroConcurrentProbe (
            KeyA nvarchar(40) NOT NULL,
            KeyB nvarchar(40) NOT NULL,
            Payload nvarchar(100) NOT NULL,
            Version rowversion NOT NULL,
            CONSTRAINT PK_PasseroConcurrentProbe PRIMARY KEY (KeyA, KeyB)
        );
        INSERT INTO ##PasseroConcurrentProbe(KeyA, KeyB, Payload)
            VALUES ('A','B','original');
        """;

    public static async Task<int> RunAsync(string connectionString)
    {
        // This owner connection stays open for the entire test, so the global
        // temp table remains alive even while worker connections close.
        using var owner = new SqlConnection(connectionString);
        await owner.OpenAsync();
        bool locked = false;
        bool created = false;
        try
        {
            var result = await ScalarInt(owner, $"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock
                    @Resource = '{LockResource}',
                    @LockMode = 'Exclusive',
                    @LockOwner = 'Session',
                    @LockTimeout = 10000;
                SELECT @result;
                """);
            if (result < 0)
                throw new InvalidOperationException("Could not acquire the exclusive test application lock.");
            locked = true;

            if (await ScalarInt(owner, "SELECT CASE WHEN OBJECT_ID('tempdb.." + TableName + "') IS NULL THEN 0 ELSE 1 END") != 0)
                throw new InvalidOperationException("The global temp table already exists; refusing to overwrite a different session.");

            await Exec(owner, null, CreateSql);
            created = true;
            var passed = 0;
            await EfCoreTwoConnectionConflict(owner, connectionString);
            passed++;
            Console.WriteLine("PASS EF Core two separate concurrent SQL transactions detect stale rowversion");
            passed++;
            Console.WriteLine("PASS EF Core concurrent conflict preserves committed data");

            await DapperGuardedConcurrentUpdate(owner, connectionString);
            passed++;
            Console.WriteLine("PASS Dapper guarded update reports 0 rows for stale rowversion");
            passed++;
            Console.WriteLine("PASS Dapper concurrency guard preserves committed data");

            await TwoConnectionLockTimeout(owner, connectionString);
            passed++;
            Console.WriteLine("PASS two separate connections detect SQL lock timeout (1222)");
            passed++;
            Console.WriteLine("PASS lock-timeout transactions rollback with data intact");

            Console.WriteLine($"TEMP TWO-CONNECTION CONCURRENCY PROBE: Passed={passed}; Failed=0");
            return passed;
        }
        finally
        {
            if (created)
            {
                await Exec(owner, null, "DROP TABLE ##PasseroConcurrentProbe");
                Console.WriteLine("Global temporary concurrency table DROPPED.");
            }
            if (locked)
                await Exec(owner, null, $"EXEC sys.sp_releaseapplock @Resource='{LockResource}', @LockOwner='Session'");
        }
    }

    private static async Task EfCoreTwoConnectionConflict(SqlConnection owner, string connectionString)
    {
        using var writerA = new SqlConnection(connectionString);
        using var writerB = new SqlConnection(connectionString);
        await writerA.OpenAsync();
        await writerB.OpenAsync();
        await AssertSeparateSessions(writerA, writerB);

        using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore, writerA, new[] { typeof(ConcurrentVersionedRow) });
        db.BeginTransaction();
        try
        {
            var ef = db.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>();
            var entity = ef.Set<ConcurrentVersionedRow>().Single(x => x.KeyA == "A" && x.KeyB == "B");
            if (entity.Version.Length != 8)
                throw new InvalidOperationException("EF Core did not materialize rowversion.");

            // A is still in an open transaction while B commits its own.
            using (var secondTransaction = writerB.BeginTransaction(IsolationLevel.ReadCommitted))
            {
                await Exec(writerB, secondTransaction,
                    "UPDATE ##PasseroConcurrentProbe SET Payload='writer B committed' WHERE KeyA='A' AND KeyB='B'");
                secondTransaction.Commit();
            }

            entity.Payload = "writer A stale";
            bool conflict = false;
            try
            {
                db.SaveChanges();
            }
            catch (DbUpdateConcurrencyException)
            {
                conflict = true;
            }
            if (!conflict)
                throw new InvalidOperationException("EF Core did not reject the stale update from connection A.");
        }
        finally
        {
            db.RollbackTransaction();
        }
        if (await ScalarString(owner, "SELECT Payload FROM ##PasseroConcurrentProbe WHERE KeyA='A' AND KeyB='B'")
            != "writer B committed")
            throw new InvalidOperationException("EF Core conflict overwrote the independently committed value.");
    }

    private static async Task DapperGuardedConcurrentUpdate(SqlConnection owner, string connectionString)
    {
        using var writerA = new SqlConnection(connectionString);
        using var writerB = new SqlConnection(connectionString);
        await writerA.OpenAsync();
        await writerB.OpenAsync();
        await AssertSeparateSessions(writerA, writerB);

        using var db = new DapperDbContext(writerA, ownsConnection: false);
        db.BeginTransaction();
        try
        {
            var snapshot = db.SqlQuery<ConcurrentVersionedRow>(
                "SELECT * FROM ##PasseroConcurrentProbe WHERE KeyA='A' AND KeyB='B'").Single();
            if (snapshot.Version.Length != 8)
                throw new InvalidOperationException("Dapper did not materialize rowversion.");

            using (var secondTransaction = writerB.BeginTransaction(IsolationLevel.ReadCommitted))
            {
                await Exec(writerB, secondTransaction,
                    "UPDATE ##PasseroConcurrentProbe SET Payload='dapper writer B committed' WHERE KeyA='A' AND KeyB='B'");
                secondTransaction.Commit();
            }

            // Dapper.Contrib MarkModified has no automatic rowversion predicate.
            // The caller must use an explicit guarded UPDATE for optimistic concurrency.
            int changed = db.ExecuteSql(
                "UPDATE ##PasseroConcurrentProbe SET Payload=@payload WHERE KeyA=@a AND KeyB=@b AND Version=@expected",
                new { payload = "dapper writer A stale", a = "A", b = "B", expected = snapshot.Version });
            if (changed != 0)
                throw new InvalidOperationException("Dapper guarded update did not reject the stale token.");
        }
        finally
        {
            db.RollbackTransaction();
        }
        if (await ScalarString(owner, "SELECT Payload FROM ##PasseroConcurrentProbe WHERE KeyA='A' AND KeyB='B'")
            != "dapper writer B committed")
            throw new InvalidOperationException("Dapper guarded update overwrote the independently committed value.");
    }

    private static async Task TwoConnectionLockTimeout(SqlConnection owner, string connectionString)
    {
        var before = await ScalarString(owner, "SELECT Payload FROM ##PasseroConcurrentProbe WHERE KeyA='A' AND KeyB='B'");
        using var locker = new SqlConnection(connectionString);
        using var waiter = new SqlConnection(connectionString);
        await locker.OpenAsync();
        await waiter.OpenAsync();
        await AssertSeparateSessions(locker, waiter);

        using var txA = locker.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            await Exec(locker, txA,
                "UPDATE ##PasseroConcurrentProbe SET Payload='uncommitted locker' WHERE KeyA='A' AND KeyB='B'");

            using var txB = waiter.BeginTransaction(IsolationLevel.ReadCommitted);
            try
            {
                SqlException? timeout = null;
                try
                {
                    await Exec(waiter, txB,
                        "SET LOCK_TIMEOUT 600; UPDATE ##PasseroConcurrentProbe SET Payload='waiter blocked' WHERE KeyA='A' AND KeyB='B'");
                }
                catch (SqlException ex)
                {
                    timeout = ex;
                }
                if (timeout?.Number != 1222)
                    throw new InvalidOperationException("SQL lock timeout 1222 was not detected on the competing session.");
            }
            finally
            {
                txB.Rollback();
            }
        }
        finally
        {
            txA.Rollback();
        }

        if (await ScalarString(owner, "SELECT Payload FROM ##PasseroConcurrentProbe WHERE KeyA='A' AND KeyB='B'") != before)
            throw new InvalidOperationException("Rollback after lock timeout altered the committed value.");
    }

    private static async Task AssertSeparateSessions(SqlConnection a, SqlConnection b)
    {
        var spidA = await ScalarInt(a, "SELECT @@SPID");
        var spidB = await ScalarInt(b, "SELECT @@SPID");
        if (spidA == spidB)
            throw new InvalidOperationException("Concurrency test must use two distinct SQL Server sessions.");
    }

    private static async Task Exec(SqlConnection connection, IDbTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        if (transaction != null)
            command.Transaction = (SqlTransaction)transaction;
        command.CommandTimeout = 12;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> ScalarInt(SqlConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<string?> ScalarString(SqlConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return (string?)await cmd.ExecuteScalarAsync();
    }
}

[Dapper.Contrib.Extensions.Table("##PasseroConcurrentProbe")]
[System.ComponentModel.DataAnnotations.Schema.Table("##PasseroConcurrentProbe")]
public sealed class ConcurrentVersionedRow
{
    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyA { get; set; } = "";

    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyB { get; set; } = "";

    public string Payload { get; set; } = "";

    [Timestamp]
    public byte[] Version { get; set; } = Array.Empty<byte>();
}
