using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Passero.Framework;

internal static class BatchAtomicityChecks
{
    private static void ExpectFailure(Func<ExecutionResult> action)
    {
        try
        {
            var result = action();
            if (result.ResultCode != ExecutionResultCodes.Failed)
                throw new InvalidOperationException("Expected failed result or database exception.");
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601) { }
        catch (DBConcurrencyException) { }
    }

    private static async Task ExpectFailureAsync(Func<Task<ExecutionResult>> action)
    {
        try
        {
            var result = await action();
            if (result.ResultCode != ExecutionResultCodes.Failed)
                throw new InvalidOperationException("Expected failed result or database exception.");
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601) { }
        catch (DBConcurrencyException) { }
    }

    private const string Table = "#PasseroCompositeWriteProbe";
    private const string Create = @"CREATE TABLE #PasseroCompositeWriteProbe
      (KeyA nvarchar(40) NOT NULL, KeyB nvarchar(40) NOT NULL,
       Payload nvarchar(100) NOT NULL,
       CONSTRAINT PK_PasseroBatchAtomic PRIMARY KEY(KeyA,KeyB))";

    private static async Task<int> Count(SqlConnection c, SqlTransaction t)
    {
        using var cmd = new SqlCommand("SELECT COUNT(*) FROM " + Table, c, t);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<string?> Payload(SqlConnection c, SqlTransaction t, string key)
    {
        using var cmd = new SqlCommand("SELECT Payload FROM " + Table + " WHERE KeyA=@key AND KeyB='1'", c, t);
        cmd.Parameters.AddWithValue("@key", key);
        return (string?)await cmd.ExecuteScalarAsync();
    }

    private static async Task Seed(SqlConnection c, SqlTransaction t)
    {
        using var cmd = new SqlCommand("INSERT INTO " + Table +
            " (KeyA,KeyB,Payload) VALUES ('A','1','original A'),('B','1','original B')", c, t);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<int> RunAsync(string connectionString)
    {
        int passed = 0;
        using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using var outer = connection.BeginTransaction();
        try
        {
            using (var cmd = new SqlCommand(Create, connection, outer))
                await cmd.ExecuteNonQueryAsync();

            using var repository = new Repository<TempCompositeRow>();
            repository.DbConnection = connection;
            repository.DbTransaction = outer;

            var duplicates = new[]
            {
                new TempCompositeRow { KeyA="X", KeyB="1", Payload="valid" },
                new TempCompositeRow { KeyA="X", KeyB="1", Payload="duplicate" }
            };
            ExpectFailure(() => repository.InsertItems(duplicates, outer));
            if (
                await Count(connection, outer) != 0 ||
                repository.ModelItemsShadow.Count != 0)
                throw new InvalidOperationException("INSERT batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic INSERT rollback on second-row duplicate key");

            await ExpectFailureAsync(() => repository.InsertItemsAsync(duplicates, outer));
            if (
                await Count(connection, outer) != 0 ||
                repository.ModelItemsShadow.Count != 0)
                throw new InvalidOperationException("Async INSERT batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic INSERT async rollback");

            await Seed(connection, outer);
            repository.ModelItems = new List<TempCompositeRow>
            {
                new() { KeyA="A", KeyB="1", Payload="updated A" },
                new() { KeyA="MISSING", KeyB="1", Payload="updated missing" }
            };
            repository.ModelItemsShadow = new List<TempCompositeRow>
            {
                new() { KeyA="A", KeyB="1", Payload="original A" },
                new() { KeyA="MISSING", KeyB="1", Payload="original missing" }
            };
            ExpectFailure(() => repository.UpdateItems(Transaction: outer));
            if (
                await Payload(connection,outer,"A") != "original A" ||
                repository.ModelItemsShadow[0].Payload != "original A")
                throw new InvalidOperationException("UPDATE batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic UPDATE rollback on second-row missing key");

            await ExpectFailureAsync(() => repository.UpdateItemsAsync(Transaction: outer));
            if (
                await Payload(connection,outer,"A") != "original A" ||
                repository.ModelItemsShadow[0].Payload != "original A")
                throw new InvalidOperationException("Async UPDATE batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic UPDATE async rollback");

            var before = await Count(connection, outer);
            ExpectFailure(() => repository.DeleteItems(new []
            {
                new TempCompositeRow { KeyA="A", KeyB="1" },
                new TempCompositeRow { KeyA="MISSING", KeyB="1" }
            }, outer));
            if (
                await Count(connection,outer) != before ||
                await Payload(connection,outer,"A") != "original A")
                throw new InvalidOperationException("DELETE batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic DELETE rollback on second-row missing key");

            await ExpectFailureAsync(() => repository.DeleteItemsAsync(new []
            {
                new TempCompositeRow { KeyA="A", KeyB="1" },
                new TempCompositeRow { KeyA="MISSING", KeyB="1" }
            }, outer));
            if (
                await Count(connection,outer) != before ||
                await Payload(connection,outer,"A") != "original A")
                throw new InvalidOperationException("Async DELETE batch did not rollback fully.");
            passed++;
            Console.WriteLine("PASS atomic DELETE async rollback");

            // Verify savepoint rollback did not invalidate the caller transaction:
            // it must remain usable and preserve work preceding the batch.
            if (await Count(connection,outer) != 2)
                throw new InvalidOperationException("External transaction became invalid.");
            passed++;
            Console.WriteLine("PASS external SQL transaction remains usable after savepoint rollback");

            // Legacy overloads must follow the same atomicity contract.
            var explicitItems = new []
            {
                new TempCompositeRow { KeyA="A", KeyB="1", Payload="legacy update" },
                new TempCompositeRow { KeyA="MISSING", KeyB="1", Payload="missing" }
            };
            var explicitShadows = new []
            {
                new TempCompositeRow { KeyA="A", KeyB="1", Payload="original A" },
                new TempCompositeRow { KeyA="MISSING", KeyB="1", Payload="missing original" }
            };
            ExpectFailure(() => repository.UpdateItemsEx(explicitItems, explicitShadows, outer));
            if (
                await Payload(connection,outer,"A") != "original A" ||
                explicitShadows[0].Payload != "original A")
                throw new InvalidOperationException("Legacy sync UPDATE batch was not atomic.");
            passed++;
            Console.WriteLine("PASS legacy UpdateItemsEx uses atomic rollback");

            await ExpectFailureAsync(() => repository.UpdateItemsExAsync(explicitItems, explicitShadows, outer));
            if (
                await Payload(connection,outer,"A") != "original A" ||
                explicitShadows[0].Payload != "original A")
                throw new InvalidOperationException("Legacy async UPDATE batch was not atomic.");
            passed++;
            Console.WriteLine("PASS legacy UpdateItemsExAsync uses atomic rollback");

            // Successful execution within an external transaction is not a COMMIT.
            var externalNew = new []
            {
                new TempCompositeRow { KeyA="C", KeyB="1", Payload="pending" }
            };
            var pendingInsert = repository.InsertItems(externalNew, outer);
            if (pendingInsert.ResultCode != ExecutionResultCodes.Success ||
                await Count(connection,outer) != 3 ||
                repository.ModelItemsShadow.Count != 2)
                throw new InvalidOperationException("External INSERT was committed to model state prematurely.");
            passed++;
            Console.WriteLine("PASS external INSERT defers model state until caller commit");

            var pendingDelete = repository.DeleteItems(externalNew, outer);
            if (pendingDelete.ResultCode != ExecutionResultCodes.Success ||
                await Count(connection,outer) != 2 ||
                repository.ModelItemsShadow.Count != 2)
                throw new InvalidOperationException("External DELETE was committed to model state prematurely.");
            passed++;
            Console.WriteLine("PASS external DELETE defers model state until caller commit");

            var oneUpdate = new [] { new TempCompositeRow { KeyA="A", KeyB="1", Payload="pending update" } };
            var oneShadow = new [] { new TempCompositeRow { KeyA="A", KeyB="1", Payload="original A" } };
            var pendingUpdate = repository.UpdateItemsEx(oneUpdate, oneShadow, outer);
            if (pendingUpdate.ResultCode != ExecutionResultCodes.Success ||
                await Payload(connection,outer,"A") != "pending update" ||
                oneShadow[0].Payload != "original A" ||
                repository.ModelItemsShadow[0].Payload != "original A")
                throw new InvalidOperationException("External UPDATE updated shadow before caller commit.");
            passed++;
            Console.WriteLine("PASS external UPDATE defers shadow until caller commit");

            return passed;
        }
        finally
        {
            outer.Rollback();
            Console.WriteLine("Batch atomicity temporary-table transaction ROLLED BACK.");
        }
    }
}
