using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Passero.Framework;

internal static class BatchOwnedCommitChecks
{
    private static async Task<int> Count(SqlConnection c)
    {
        using var q = new SqlCommand("SELECT COUNT(*) FROM #PasseroCompositeWriteProbe", c);
        return Convert.ToInt32(await q.ExecuteScalarAsync());
    }

    public static async Task<int> RunAsync(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using (var cmd = new SqlCommand(@"CREATE TABLE #PasseroCompositeWriteProbe
            (KeyA nvarchar(40) NOT NULL, KeyB nvarchar(40) NOT NULL,
             Payload nvarchar(100) NOT NULL,
             CONSTRAINT PK_PasseroBatchOwned PRIMARY KEY(KeyA,KeyB))", connection))
            await cmd.ExecuteNonQueryAsync();

        using var repo = new Repository<TempCompositeRow>();
        repo.DbConnection = connection;
        var a = new TempCompositeRow { KeyA="A", KeyB="1", Payload="one" };
        var b = new TempCompositeRow { KeyA="B", KeyB="1", Payload="two" };

        var insert = repo.InsertItems(new[] {a,b});
        if (insert.ResultCode != ExecutionResultCodes.Success ||
            await Count(connection) != 2 ||
            repo.ModelItemsShadow.Count != 2)
            throw new InvalidOperationException("Owned INSERT did not commit records and snapshots.");
        Console.WriteLine("PASS local transaction commits INSERT batch and snapshots");

        a.Payload = "changed one";
        b.Payload = "changed two";
        var update = await repo.UpdateItemsAsync();
        if (update.ResultCode != ExecutionResultCodes.Success ||
            repo.ModelItemsShadow[0].Payload != "changed one" ||
            repo.ModelItemsShadow[1].Payload != "changed two")
            throw new InvalidOperationException("Owned UPDATE did not commit changed snapshots.");
        Console.WriteLine("PASS local transaction commits UPDATE batch and snapshots");

        using (var cmd = new SqlCommand("SELECT COUNT(*) FROM #PasseroCompositeWriteProbe WHERE Payload LIKE 'changed %'", connection))
            if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) != 2)
                throw new InvalidOperationException("Owned UPDATE did not change both SQL rows.");

        var delete = await repo.DeleteItemsAsync(new [] {a,b});
        if (delete.ResultCode != ExecutionResultCodes.Success ||
            await Count(connection) != 0 ||
            repo.ModelItems?.Count != 0 ||
            repo.ModelItemsShadow.Count != 0)
            throw new InvalidOperationException("Owned DELETE did not synchronize collection after commit.");
        Console.WriteLine("PASS local transaction commits DELETE batch and collection state");

        // A caller-supplied subset may have an order unrelated to the
        // repository's tracked list. Never overwrite a different shadow.
        var c = new TempCompositeRow { KeyA="C", KeyB="1", Payload="c-original" };
        var d = new TempCompositeRow { KeyA="D", KeyB="1", Payload="d-original" };
        var reinsert = repo.InsertItems(new[] { c, d });
        if (reinsert.ResultCode != ExecutionResultCodes.Success)
            throw new InvalidOperationException("Cannot seed reordered-update regression.");

        d.Payload = "d-updated";
        var reorderedUpdate = repo.UpdateItemsEx(
            new[] { d },
            new[] { new TempCompositeRow { KeyA="D", KeyB="1", Payload="d-original" } });
        if (reorderedUpdate.ResultCode != ExecutionResultCodes.Success ||
            repo.ModelItemsShadow.Count != 2 ||
            repo.ModelItemsShadow[0].Payload != "c-original" ||
            repo.ModelItemsShadow[1].Payload != "d-updated")
            throw new InvalidOperationException("Subset UPDATE changed the wrong tracked snapshot.");
        Console.WriteLine("PASS subset UPDATE synchronizes only matching tracked instance");

        // The database COMMIT precedes snapshot acceptance. If application
        // state is read-only, the write has still succeeded and must not be
        // misreported as a rollback or a retryable failed INSERT/UPDATE.
        repo.ModelItemsShadow = new System.Collections.ObjectModel.ReadOnlyCollection<TempCompositeRow>(
            new List<TempCompositeRow>(repo.ModelItemsShadow));
        d.Payload = "d-committed";
        var warning = repo.UpdateItemsEx(
            new[] { d },
            new[] { new TempCompositeRow { KeyA="D", KeyB="1", Payload="d-updated" } });
        using (var cmd = new SqlCommand(
            "SELECT Payload FROM #PasseroCompositeWriteProbe WHERE KeyA='D' AND KeyB='1'", connection))
        {
            if (warning.ResultCode != ExecutionResultCodes.Warning ||
                !warning.ResultMessage.Contains("confermata", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((string?)await cmd.ExecuteScalarAsync(), "d-committed", StringComparison.Ordinal))
                throw new InvalidOperationException("Post-COMMIT state error was reported as database failure.");
        }
        Console.WriteLine("PASS post-COMMIT shadow failure is Warning; SQL changes remain committed");

        // ReadOnlyCollection was deliberately injected to simulate the failure.
        // Restore a mutable collection so Repository.Dispose can clear state.
        repo.ModelItemsShadow = new List<TempCompositeRow>(repo.ModelItemsShadow);
        return 5;
    }
}
