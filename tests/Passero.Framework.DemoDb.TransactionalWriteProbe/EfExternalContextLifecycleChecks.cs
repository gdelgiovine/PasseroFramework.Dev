using System;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using DbContext = Microsoft.EntityFrameworkCore.DbContext;
using Microsoft.EntityFrameworkCore.Storage;
using Passero.Framework.Base;

/// <summary>
/// Phase 10: SQL LIVE probe for native transactions that belong to the caller.
/// No schema changes or permanent DML: SQL operations remain read-only or
/// inside an external transaction that is always rolled back.
/// </summary>
internal static class EfExternalContextLifecycleChecks
{
    public static async Task<int> RunAsync(string connectionString)
    {
        int passed = 0;

        // Transaction is created by an external DbContext, not the Passero adapter.
        using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            var externalOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder().UseSqlServer(connection).Options;
            using var external = new DbContext(externalOptions);
            using var adapter = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection);
            adapter.SetDbContext(external);

            using (var callerTransaction = await external.Database.BeginTransactionAsync())
            {
                if (!ReferenceEquals(adapter.CurrentTransaction, callerTransaction.GetDbTransaction()))
                    throw new InvalidOperationException("External native EF transaction is not exposed by Passero.");

                ExpectInvalidOperation(() => adapter.BeginTransaction(), "nested adapter BeginTransaction");
                await ExpectInvalidOperationAsync(() => adapter.BeginTransactionAsync(),
                    "nested adapter BeginTransactionAsync");
                ExpectInvalidOperation(() => adapter.CommitTransaction(), "external commit ownership");
                ExpectInvalidOperation(() => adapter.RollbackTransaction(), "external rollback ownership");
                ExpectInvalidOperation(() => adapter.ResetDbContext(), "reset during external transaction");
                using var alternate = new DbContext(externalOptions);
                ExpectInvalidOperation(() => adapter.SetDbContext(alternate),
                    "switch during external transaction");

                if (!ReferenceEquals(external.Database.CurrentTransaction, callerTransaction))
                    throw new InvalidOperationException("The caller-owned transaction was changed by Passero.");

                await callerTransaction.RollbackAsync();
            }

            adapter.ResetDbContext();
            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException("Reset closed the borrowed connection.");
            passed++;
            Console.WriteLine("PASS EF CORE external native transaction cannot be hijacked or detached");

            adapter.SetDbContext(external);
            adapter.Dispose();
            // The borrowed external DbContext and SQL connection must still work.
            if (!ReferenceEquals(external.Database.GetDbConnection(), connection))
                throw new InvalidOperationException("Passero disposed the borrowed external EF context.");
            using (var verify = connection.CreateCommand())
            {
                verify.CommandText = "SELECT 1";
                if (Convert.ToInt32(await verify.ExecuteScalarAsync()) != 1)
                    throw new InvalidOperationException("Borrowed SQL connection no longer works.");
            }
            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException("Passero closed borrowed SQL connection.");
            passed++;
            Console.WriteLine("PASS EF CORE adapter disposal leaves borrowed context and connection usable");
        }

        // A transaction started through Passero on an external DbContext is
        // owned by Passero. It must be rolled back upon adapter disposal.
        using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            var externalOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder().UseSqlServer(connection).Options;
            using var external = new DbContext(externalOptions);
            var adapter = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection);
            adapter.SetDbContext(external);
            var owned = adapter.BeginTransaction();
            if (owned == null || adapter.CurrentTransaction == null)
                throw new InvalidOperationException("Adapter transaction was not activated.");
            ExpectInvalidOperation(() => adapter.ResetDbContext(), "reset during adapter transaction");
            using var alternate = new DbContext(externalOptions);
            ExpectInvalidOperation(() => adapter.SetDbContext(alternate),
                "switch during adapter transaction");

            adapter.Dispose();
            if (external.Database.CurrentTransaction != null)
                throw new InvalidOperationException("Disposal left a transaction on external EF Core context.");
            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException("Disposal closed borrowed SQL connection.");

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            if (Convert.ToInt32(await command.ExecuteScalarAsync()) != 1)
                throw new InvalidOperationException("Borrowed SQL connection no longer works.");
            passed++;
            Console.WriteLine("PASS EF CORE adapter-owned transaction rolled back on Dispose");
        }

        // Explicit caller-owned EF context must survive asynchronous disposal.
        using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            var externalOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder().UseSqlServer(connection).Options;
            using var external = new DbContext(externalOptions);
            var adapter = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection);
            adapter.SetDbContext(external);
            await adapter.BeginTransactionAsync();
            await ((IAsyncDisposable)adapter).DisposeAsync();
            if (external.Database.CurrentTransaction != null)
                throw new InvalidOperationException("DisposeAsync left an adapter-owned native transaction.");
            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException("DisposeAsync closed borrowed SQL connection.");
            passed++;
            Console.WriteLine("PASS EF CORE adapter-owned transaction rolled back on DisposeAsync");
        }

        return passed;
    }

    private static void ExpectInvalidOperation(Action action, string scenario)
    {
        try
        {
            action();
            throw new InvalidOperationException("Expected rejection did not occur: " + scenario);
        }
        catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Expected rejection"))
        {
            // Expected. Any other exception category fails the probe.
        }
    }

    private static async Task ExpectInvalidOperationAsync(
        Func<Task<IDbTransaction>> action, string scenario)
    {
        try
        {
            await action();
            throw new InvalidOperationException("Expected rejection did not occur: " + scenario);
        }
        catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Expected rejection"))
        {
            // Expected.
        }
    }
}
