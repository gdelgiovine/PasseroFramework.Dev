using System.Data;
using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Passero.Framework.Base;
using Dapper.Contrib.Extensions;

// The temporary table is session-local, created in tempdb, and is always rolled
// back. No permanent tables, database schema or user data are modified.
var server = Environment.GetEnvironmentVariable("PASSERO_DEMO_SQL_SERVER");
var supplied = Environment.GetEnvironmentVariable("PASSERO_DEMO_DB_CONNECTION_STRING");
var trustCert = string.Equals(Environment.GetEnvironmentVariable("PASSERO_DEMO_TRUST_SERVER_CERTIFICATE"), "true", StringComparison.OrdinalIgnoreCase);
if (string.IsNullOrWhiteSpace(server) && string.IsNullOrWhiteSpace(supplied))
{
    Console.WriteLine("SKIPPED: no SQL Server configured.");
    return 2;
}

var builder = !string.IsNullOrWhiteSpace(server)
    ? new SqlConnectionStringBuilder { DataSource = server, InitialCatalog = "pubs", IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = trustCert }
    : new SqlConnectionStringBuilder(supplied);
builder.ApplicationName = "Passero.CompositeTempWriteProbe";
builder.ConnectTimeout = 12;
if (!string.Equals(builder.InitialCatalog, "pubs", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Refusing write probe: expected database 'pubs'.");
    return 2;
}

const string createTable = @"CREATE TABLE #PasseroCompositeWriteProbe (
  KeyA nvarchar(40) NOT NULL,
  KeyB nvarchar(40) NOT NULL,
  Payload nvarchar(100) NOT NULL,
  CONSTRAINT PK_PasseroCompositeWriteProbe PRIMARY KEY (KeyA, KeyB)
)";
const string selectPayload = "SELECT Payload FROM #PasseroCompositeWriteProbe WHERE KeyA=@a AND KeyB=@b";
const string countRows = "SELECT COUNT(*) FROM #PasseroCompositeWriteProbe";
const string checkSql = "No permanent pubs table is modified; tempdb session table only.";

static async Task<int> ScalarCount(SqlConnection connection, IDbTransaction transaction)
{
    using var command = connection.CreateCommand();
    command.Transaction = (SqlTransaction)transaction;
    command.CommandText = countRows;
    return Convert.ToInt32(await command.ExecuteScalarAsync());
}

static async Task<string?> ScalarPayload(SqlConnection connection, IDbTransaction transaction)
{
    using var command = connection.CreateCommand();
    command.Transaction = (SqlTransaction)transaction;
    command.CommandText = selectPayload;
    command.Parameters.AddWithValue("@a", "A");
    command.Parameters.AddWithValue("@b", "B");
    return (string?)await command.ExecuteScalarAsync();
}

static async Task CreateTemp(SqlConnection connection, IDbTransaction transaction)
{
    using var command = connection.CreateCommand();
    command.Transaction = (SqlTransaction)transaction;
    command.CommandText = createTable;
    await command.ExecuteNonQueryAsync();
}

int passed = 0;
string phase = "connect";
try
{
    Console.WriteLine(checkSql);

    // Dapper.Contrib: INSERT, UPDATE, DELETE through framework context.
    using (var connection = new SqlConnection(builder.ConnectionString))
    {
        await connection.OpenAsync();
        using var db = new DapperDbContext(connection, ownsConnection: false);
        db.BeginTransaction();
        try
        {
            phase = "dapper-create-temp";
            await CreateTemp(connection, db.CurrentTransaction);
            phase = "dapper-insert";
            var row = new TempCompositeRow { KeyA = "A", KeyB = "B", Payload = "initial" };
            db.Add(row);
            if (await ScalarCount(connection, db.CurrentTransaction) != 1
                || await ScalarPayload(connection, db.CurrentTransaction) != "initial")
                throw new InvalidOperationException("Dapper insert did not persist the composite-key row inside the transaction.");
            passed++;
            Console.WriteLine("PASS Dapper composite INSERT");

            phase = "dapper-update";
            row.Payload = "updated";
            db.MarkModified(row);
            if (await ScalarPayload(connection, db.CurrentTransaction) != "updated")
                throw new InvalidOperationException("Dapper update did not change the composite-key row.");
            passed++;
            Console.WriteLine("PASS Dapper composite UPDATE");

            phase = "dapper-delete";
            db.Remove(row);
            if (await ScalarCount(connection, db.CurrentTransaction) != 0)
                throw new InvalidOperationException("Dapper delete left the composite-key row.");
            passed++;
            Console.WriteLine("PASS Dapper composite DELETE");
        }
        finally
        {
            phase = "dapper-rollback";
            db.RollbackTransaction();
            Console.WriteLine("Dapper temporary-table transaction ROLLED BACK.");
        }
    }

    // EF Core: same composite model, but a separate isolated SQL session.
    using (var connection = new SqlConnection(builder.ConnectionString))
    {
        await connection.OpenAsync();
        using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection, new[] { typeof(TempCompositeRow) });
        db.BeginTransaction();
        try
        {
            phase = "efcore-create-temp";
            await CreateTemp(connection, db.CurrentTransaction);
            phase = "efcore-insert";
            var row = new TempCompositeRow { KeyA = "A", KeyB = "B", Payload = "initial" };
            db.Add(row);
            if (db.SaveChanges() != 1 || await ScalarPayload(connection, db.CurrentTransaction) != "initial")
                throw new InvalidOperationException("EF Core insert did not persist the composite-key row.");
            passed++;
            Console.WriteLine("PASS EF Core composite INSERT");

            phase = "efcore-update";
            row.Payload = "updated";
            db.MarkModified(row);
            if (db.SaveChanges() != 1 || await ScalarPayload(connection, db.CurrentTransaction) != "updated")
                throw new InvalidOperationException("EF Core update did not change the composite-key row.");
            passed++;
            Console.WriteLine("PASS EF Core composite UPDATE");

            phase = "efcore-delete";
            db.Remove(row);
            if (db.SaveChanges() != 1 || await ScalarCount(connection, db.CurrentTransaction) != 0)
                throw new InvalidOperationException("EF Core delete left the composite-key row.");
            passed++;
            Console.WriteLine("PASS EF Core composite DELETE");
        }
        finally
        {
            phase = "efcore-rollback";
            db.RollbackTransaction();
            Console.WriteLine("EF Core temporary-table transaction ROLLED BACK.");
        }
    }

    // Repository<T>: an explicit UPDATE on a detached model must never use
    // the primary key from an unrelated currently selected model.
    phase = "repository-detached-update";
    using (var connection = new SqlConnection(builder.ConnectionString))
    {
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction();
        try
        {
            await CreateTemp(connection, transaction);
            using (var seed = connection.CreateCommand())
            {
                seed.Transaction = transaction;
                seed.CommandText = @"INSERT INTO #PasseroCompositeWriteProbe(KeyA,KeyB,Payload)
                    VALUES ('A','1','first'),('B','2','second')";
                await seed.ExecuteNonQueryAsync();
            }

            using var repository = new Passero.Framework.Repository<TempCompositeRow>();
            repository.DbConnection = connection;
            repository.DbTransaction = transaction;
            repository.ModelItems = new List<TempCompositeRow>
            {
                new() { KeyA = "A", KeyB = "1", Payload = "first" }
            };
            repository.ModelItemsShadow = new List<TempCompositeRow>
            {
                new() { KeyA = "A", KeyB = "1", Payload = "first" }
            };
            repository.CurrentModelItemIndex = 0;

            var result = repository.UpdateItemEx(
                new TempCompositeRow { KeyA = "B", KeyB = "2", Payload = "second updated" },
                new TempCompositeRow { KeyA = "B", KeyB = "2", Payload = "second" },
                transaction);
            if (result.ResultCode != Passero.Framework.ExecutionResultCodes.Success
                || Convert.ToInt32(result.Value) != 1)
                throw new InvalidOperationException("Repository detached UPDATE failed.");

            using var verify = connection.CreateCommand();
            verify.Transaction = transaction;
            verify.CommandText = @"SELECT COUNT(*) FROM #PasseroCompositeWriteProbe
                WHERE (KeyA='A' AND KeyB='1' AND Payload='first')
                   OR (KeyA='B' AND KeyB='2' AND Payload='second updated')";
            if (Convert.ToInt32(await verify.ExecuteScalarAsync()) != 2)
                throw new InvalidOperationException("Repository detached UPDATE modified an unrelated key.");

            if (repository.ModelItem?.KeyA != "A" || repository.ModelItemShadow?.KeyA != "A")
                throw new InvalidOperationException("Repository detached UPDATE corrupted current selection.");

            passed++;
            Console.WriteLine("PASS Repository detached UPDATE uses explicit shadow and preserves selected record");
        }
        finally
        {
            transaction.Rollback();
            Console.WriteLine("Repository detached UPDATE temporary transaction ROLLED BACK.");
        }
    }

    Console.WriteLine($"TEMP COMPOSITE WRITE PROBE: Passed={passed}; Failed=0");

    // Casi anomali su ulteriori connessioni e tabelle #temp indipendenti.
    phase = "composite-anomalies";
    passed += await CompositeAnomalyChecks.RunAsync(builder.ConnectionString);

    // Concorrenza vera: due sessioni SQL indipendenti, due transazioni
    // sovrapposte e una tabella ##temp condivisa con DROP in finally.
    phase = "two-connection-concurrency";
    passed += await TwoConnectionConcurrencyChecks.RunAsync(builder.ConnectionString);
    // Validate atomic batch rollback after a partially successful loop.
    phase = "batch-atomicity";
    passed += await BatchAtomicityChecks.RunAsync(builder.ConnectionString);
    phase = "batch-owned-commit";
    passed += await BatchOwnedCommitChecks.RunAsync(builder.ConnectionString);
    phase = "viewmodel-write-safety";
    passed += await ViewModelWriteSafetyChecks.RunAsync(builder.ConnectionString);
    // EF Repository shares the same #temp-only safety contract.
    phase = "efrepository-write-safety";
    passed += await EfRepositoryWriteSafetyChecks.RunAsync(builder.ConnectionString);

    // External EF Core context and native caller-owned transactions, under a
    // real SQL connection but without persistent data changes.
    phase = "efcore-external-context-lifecycle";
    passed += await EfExternalContextLifecycleChecks.RunAsync(builder.ConnectionString);

    // Repository<T> must never retry application failures inside transaction scopes.
    phase = "repository-application-error-retry-guard";
    using (var transactionConnection = new SqlConnection(builder.ConnectionString))
    {
        await transactionConnection.OpenAsync();
        using var repository = new Passero.Framework.Repository<TempCompositeRow>();
        repository.DbConnection = transactionConnection;
        int attempts = 0;
        bool rejected = false;
        try
        {
            await repository.ExecuteInTransactionScope(async transaction =>
            {
                attempts++;
                await Task.Yield();
                throw new InvalidOperationException("Deliberate non-transient business failure.");
            }, retryCount: 3);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        if (!rejected || attempts != 1)
            throw new InvalidOperationException("Repository retried a non-transient application exception.");
        passed++;
        Console.WriteLine("PASS Repository transaction does not retry business exceptions");
    }
    Console.WriteLine($"TEMP COMPOSITE FULL PROBE: Passed={passed}; Failed=0");
    return 0;
}
catch (SqlException ex)
{
    Console.Error.WriteLine($"TEMP COMPOSITE WRITE PROBE FAILED ({phase}): SqlException Number={ex.Number}, State={ex.State}; Passed={passed}");
    return 1;
}
catch (Exception ex)
{
    var origin = new System.Diagnostics.StackTrace(ex, false).GetFrame(0)?.GetMethod();
    Console.Error.WriteLine($"TEMP COMPOSITE WRITE PROBE FAILED ({phase}): {ex.GetType().Name}; Origin={origin?.DeclaringType?.FullName}.{origin?.Name}; Passed={passed}");
    return 1;
}

[Dapper.Contrib.Extensions.Table("#PasseroCompositeWriteProbe")]
[System.ComponentModel.DataAnnotations.Schema.Table("#PasseroCompositeWriteProbe")]
public sealed class TempCompositeRow
{
    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyA { get; set; } = "";

    [ExplicitKey, System.ComponentModel.DataAnnotations.Key]
    public string KeyB { get; set; } = "";

    public string Payload { get; set; } = "";
}
