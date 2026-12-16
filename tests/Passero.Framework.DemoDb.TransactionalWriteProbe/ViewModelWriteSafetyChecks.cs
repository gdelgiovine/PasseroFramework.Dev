using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Passero.Framework;

/// <summary>
/// ViewModel integration tests on a session-local #temp table only.
/// No permanent pubs table is modified.
/// </summary>
internal static class ViewModelWriteSafetyChecks
{
    private const string Table = "#PasseroCompositeWriteProbe";

    public static async Task<int> RunAsync(string connectionString)
    {
        using var c = new SqlConnection(connectionString);
        await c.OpenAsync();
        using (var create = new SqlCommand(@"
            CREATE TABLE #PasseroCompositeWriteProbe (
              KeyA nvarchar(40) NOT NULL, KeyB nvarchar(40) NOT NULL,
              Payload nvarchar(100) NOT NULL,
              CONSTRAINT PK_PasseroVmProbe PRIMARY KEY(KeyA,KeyB));
            INSERT INTO #PasseroCompositeWriteProbe(KeyA,KeyB,Payload)
              VALUES ('A','1','original A'),('B','1','original B');", c))
            await create.ExecuteNonQueryAsync();

        var vm = new ViewModel<TempCompositeRow>();
        vm.DbConnection = c;
        var selected = new TempCompositeRow { KeyA = "A", KeyB = "1", Payload = "original A" };
        vm.ModelItems = new List<TempCompositeRow> { selected };
        vm.ModelItemsShadow = new List<TempCompositeRow>
        {
            new TempCompositeRow { KeyA = "A", KeyB = "1", Payload = "original A" }
        };
        vm.CurrentModelItemIndex = 0;

        // No original shadow supplied for B: the shadow of selected A MUST
        // never be passed as B's original key to Dapper.
        var detached = new TempCompositeRow { KeyA = "B", KeyB = "1", Payload = "updated B" };
        var update = vm.UpdateItemEx(detached);
        if (!update.Success || Convert.ToInt32(update.Value) != 1)
            throw new InvalidOperationException("ViewModel detached UPDATE failed.");
        using (var check = new SqlCommand(
            "SELECT COUNT(*) FROM " + Table +
            " WHERE (KeyA='A' AND Payload='original A') OR (KeyA='B' AND Payload='updated B')", c))
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) != 2)
                throw new InvalidOperationException("ViewModel detached UPDATE changed selected row A.");
        Console.WriteLine("PASS ViewModel UpdateItemEx detached uses correct original PK");

        // In BindingSource mode an explicit B must not temporarily replace
        // selected A, otherwise Dapper could use A's original PK in the WHERE.
        using (var source = new Wisej.Web.BindingSource { DataSource = vm.ModelItems })
        {
            vm.SetBindingSource(source);
            var b = new TempCompositeRow { KeyA = "B", KeyB = "1", Payload = "bound update B" };
            var boundUpdate = vm.UpdateItem(b);
            using var check = new SqlCommand(
                "SELECT COUNT(*) FROM " + Table +
                " WHERE (KeyA='A' AND Payload='original A') OR (KeyA='B' AND Payload='bound update B')", c);
            if (!boundUpdate.Success || Convert.ToInt32(await check.ExecuteScalarAsync()) != 2 ||
                !ReferenceEquals(vm.ModelItem, selected))
                throw new InvalidOperationException("BindingSource UPDATE changed an unrelated selected entity.");
        }
        vm.DataBindingMode = DataBindingMode.None;
        Console.WriteLine("PASS ViewModel bound UPDATE retains original key and selection");

        // A successful update of B must NOT replace the complete tracked list A.
        detached.Payload = "batch B";
        var batch = vm.UpdateItemsEx(
            new List<TempCompositeRow> { detached },
            new List<TempCompositeRow>
            {
                new TempCompositeRow { KeyA = "B", KeyB = "1", Payload = "bound update B" }
            });
        if (!batch.Success || vm.ModelItems.Count != 1 ||
            !ReferenceEquals(vm.ModelItems[0], selected) ||
            vm.ModelItemsShadow.Count != 1 ||
            vm.ModelItemsShadow[0].KeyA != "A")
            throw new InvalidOperationException("ViewModel subset UPDATE replaced tracked selection.");
        Console.WriteLine("PASS ViewModel batch subset does not replace tracked collection");

        // With no explicit lists, UpdateItemsEx must use the actual tracked
        // instances so Repository can accept exactly their new snapshots.
        selected.Payload = "updated tracked A";
        var tracked = vm.UpdateItemsEx();
        using (var check = new SqlCommand(
            "SELECT Payload FROM " + Table + " WHERE KeyA='A' AND KeyB='1'", c))
            if (!tracked.Success ||
                !string.Equals((string?)await check.ExecuteScalarAsync(), "updated tracked A",
                    StringComparison.Ordinal) ||
                vm.ModelItemsShadow.Count != 1 ||
                vm.ModelItemsShadow[0].Payload != "updated tracked A")
                throw new InvalidOperationException("Default ViewModel UpdateItemsEx lost tracked identity.");
        Console.WriteLine("PASS ViewModel default UpdateItemsEx updates tracked shadow");

        // An empty SELECT is a valid result, not a failed query or fake row 0.
        var empty = vm.GetItems("SELECT * FROM " + Table + " WHERE KeyA='MISSING'");
        if (!empty.Success || vm.ModelItems.Count != 0 ||
            vm.CurrentModelItemIndex != -1 || vm.ModelItem != null)
            throw new InvalidOperationException("ViewModel empty query left a false selected row.");
        Console.WriteLine("PASS ViewModel empty query clears selected index and shadows");

        // Repository already synchronizes DELETE batch collections. ViewModel
        // must not delete the same elements again or throw after COMMIT.
        var loaded = vm.GetItems("SELECT * FROM " + Table + " ORDER BY KeyA");
        if (!loaded.Success || vm.ModelItems.Count != 2)
            throw new InvalidOperationException("ViewModel reload before delete failed.");
        var deleted = vm.DeleteItems(new List<TempCompositeRow>(vm.ModelItems));
        using (var check = new SqlCommand("SELECT COUNT(*) FROM " + Table, c))
            if (!deleted.Success || Convert.ToInt32(await check.ExecuteScalarAsync()) != 0 ||
                vm.ModelItems.Count != 0)
                throw new InvalidOperationException("ViewModel double-delete handling failed.");
        Console.WriteLine("PASS ViewModel DELETE batch preserves committed success and empty state");
        return 6;
    }
}
