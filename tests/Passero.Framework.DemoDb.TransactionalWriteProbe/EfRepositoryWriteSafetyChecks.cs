using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using Passero.Framework;
using Passero.Framework.Base;

/// <summary>
/// Isolated SQL Server checks for EfRepository. All objects reside in a
/// session-local #temp table: no permanent pubs schema or rows are modified.
/// </summary>
internal static class EfRepositoryWriteSafetyChecks
{
    private const string CreateSql = @"CREATE TABLE #PasseroCompositeWriteProbe
(
    KeyA nvarchar(40) NOT NULL,
    KeyB nvarchar(40) NOT NULL,
    Payload nvarchar(100) NOT NULL,
    CONSTRAINT PK_PasseroCompositeWriteProbe PRIMARY KEY (KeyA, KeyB)
)";
    private const string SeedSql = @"INSERT INTO #PasseroCompositeWriteProbe(KeyA, KeyB, Payload)
VALUES ('A','1','original A'), ('B','2','original B')";

    private static async Task<SqlConnection> OpenSeededAsync(string connectionString)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = CreateSql;
            await command.ExecuteNonQueryAsync();
            command.CommandText = SeedSql;
            await command.ExecuteNonQueryAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<string?> GetPayloadAsync(SqlConnection connection,
        string keyA, string keyB, IDbTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction?)transaction;
        command.CommandText = @"SELECT Payload FROM #PasseroCompositeWriteProbe WHERE KeyA=@a AND KeyB=@b";
        command.Parameters.AddWithValue("@a", keyA);
        command.Parameters.AddWithValue("@b", keyB);
        return (string?)await command.ExecuteScalarAsync();
    }

    private static EfRepository<TempCompositeRow> CreateRepository(
        IPasseroDbContext context, out TempCompositeRow first, out TempCompositeRow second)
    {
        first = new TempCompositeRow { KeyA = "A", KeyB = "1", Payload = "original A" };
        second = new TempCompositeRow { KeyA = "B", KeyB = "2", Payload = "original B" };
        var repository = new EfRepository<TempCompositeRow>(context)
        {
            ModelItems = new List<TempCompositeRow> { first, second },
            ModelItemsShadow = new List<TempCompositeRow>
            {
                new() { KeyA = "A", KeyB = "1", Payload = "original A" },
                new() { KeyA = "B", KeyB = "2", Payload = "original B" }
            },
            CurrentModelItemIndex = 0,
            ModelItem = first,
            ModelItemShadow = new TempCompositeRow { KeyA = "A", KeyB = "1", Payload = "original A" }
        };
        return repository;
    }

    public static async Task<int> RunAsync(string connectionString)
    {
        int passed = 0;

        // Owned EF transaction: update one tracked row and replace its shadow
        // at the same index; no phantom third row or shadow may be added.
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            using var repository = CreateRepository(db, out var first, out var second);
            first.Payload = "updated A";
            var result = repository.UpdateItem(first);
            if (!result.Success || Convert.ToInt32(result.Value ?? 0) != 1 ||
                await GetPayloadAsync(connection, "A", "1") != "updated A" ||
                await GetPayloadAsync(connection, "B", "2") != "original B" ||
                repository.ModelItems.Count != 2 ||
                repository.ModelItemsShadow.Count != 2 ||
                repository.ModelItemsShadow[0].Payload != "updated A" ||
                repository.ModelItemsShadow[1].Payload != "original B" ||
                !ReferenceEquals(repository.ModelItem, first))
                throw new InvalidOperationException("EF repository committed UPDATE corrupted snapshots or selection.");
            passed++;
            Console.WriteLine("PASS EF repository owned UPDATE replaces shadow at the correct index");
        }

        // Detached UPDATE of B while A is selected: do not append B again or
        // switch the current selection to the entity explicitly passed.
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            using var repository = CreateRepository(db, out var first, out var second);
            var detached = new TempCompositeRow { KeyA = "B", KeyB = "2", Payload = "detached B" };
            var result = repository.UpdateItem(detached);
            if (!result.Success ||
                await GetPayloadAsync(connection, "B", "2") != "detached B" ||
                await GetPayloadAsync(connection, "A", "1") != "original A" ||
                repository.ModelItems.Count != 2 ||
                repository.ModelItemsShadow.Count != 2 ||
                !ReferenceEquals(repository.ModelItem, first) ||
                !ReferenceEquals(repository.ModelItems[1], detached) ||
                repository.ModelItemsShadow[1].Payload != "detached B")
                throw new InvalidOperationException("EF repository detached UPDATE replaced selection or duplicated a row.");
            passed++;
            Console.WriteLine("PASS EF repository detached UPDATE preserves selected key and tracked count");
        }

        // A transaction started through the EF context must not be committed
        // by the repository. After caller rollback SQL returns to its original value.
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            using var repository = CreateRepository(db, out var first, out var second);
            var transaction = db.BeginTransaction();
            second.Payload = "temporary B";
            var result = repository.UpdateItem(second, transaction);
            if (!result.Success ||
                await GetPayloadAsync(connection, "B", "2", transaction) != "temporary B" ||
                repository.ModelItemsShadow[1].Payload != "original B" ||
                !result.ResultMessage.Contains("commit o rollback"))
                throw new InvalidOperationException("EF repository prematurely accepted or committed external update.");
            db.RollbackTransaction();
            if (await GetPayloadAsync(connection, "B", "2") != "original B")
                throw new InvalidOperationException("EF repository external rollback did not restore SQL data.");
            passed++;
            Console.WriteLine("PASS EF repository external EF transaction remains caller-owned and rolls back");
        }

        // An EF-native transaction is part of the active EF DbContext even
        // when started directly through Database.BeginTransaction().
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            var native = db.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>();
            using var repository = CreateRepository(db, out var first, out var second);
            using (var nativeTransaction = native.Database.BeginTransaction())
            {
                first.Payload = "native uncommitted A";
                var result = repository.UpdateItem(first,
                    nativeTransaction.GetDbTransaction());
                if (!result.Success ||
                    !result.ResultMessage.Contains("commit o rollback") ||
                    await GetPayloadAsync(connection, "A", "1",
                        nativeTransaction.GetDbTransaction()) != "native uncommitted A" ||
                    repository.ModelItemsShadow[0].Payload != "original A")
                    throw new InvalidOperationException(
                        "EF-native transaction was not recognized or snapshots were accepted prematurely.");
                nativeTransaction.Rollback();
            }

            if (await GetPayloadAsync(connection, "A", "1") != "original A")
                throw new InvalidOperationException(
                    "EF-native rollback failed to restore original SQL data.");
            passed++;
            Console.WriteLine("PASS EF-native DbContext transaction is accepted and caller-owned");
        }

        // An arbitrary raw SqlTransaction is NOT automatically enlisted in EF.
        // Reject before SaveChanges rather than persisting outside that scope.
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            using var repository = CreateRepository(db, out var first, out var second);
            using (var transaction = connection.BeginTransaction())
            {
                first.Payload = "not permitted";
                var result = repository.UpdateItem(first, transaction);
                if (result.Success ||
                    !result.ResultMessage.Contains("DbContext") ||
                    await GetPayloadAsync(connection, "A", "1", transaction) != "original A")
                    throw new InvalidOperationException("EF repository did not fail-fast for unenlisted ADO.NET transaction.");
                transaction.Rollback();
            }
            if (await GetPayloadAsync(connection, "A", "1") != "original A")
                throw new InvalidOperationException("EF repository wrote outside supplied external transaction.");
            passed++;
            Console.WriteLine("PASS EF repository rejects unenlisted raw ADO.NET transaction");
        }

        // EF SaveChanges intentionally includes all tracked changes in a unit
        // of work; do not silently claim that UpdateItem isolates one entity.
        using (var connection = await OpenSeededAsync(connectionString))
        {
            using var db = ORMContextFactory.Create(ORMType.EntityFrameworkCore,
                connection, new[] { typeof(TempCompositeRow) });
            var ef = db.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>();
            var firstTracked = ef.Set<TempCompositeRow>().Single(x => x.KeyA == "A" && x.KeyB == "1");
            firstTracked.Payload = "tracked pending A";
            using var repository = CreateRepository(db, out var first, out var second);
            second.Payload = "explicit B";
            var result = repository.UpdateItem(second);
            if (!result.Success ||
                await GetPayloadAsync(connection, "A", "1") != "tracked pending A" ||
                await GetPayloadAsync(connection, "B", "2") != "explicit B")
                throw new InvalidOperationException("EF SaveChanges no longer persists all context-tracked changes.");
            passed++;
            Console.WriteLine("PASS EF SaveChanges unit-of-work semantics (all tracked changes)");
        }

        Console.WriteLine($"EF REPOSITORY WRITE SAFETY: Passed={passed}; Failed=0");
        return passed;
    }
}
