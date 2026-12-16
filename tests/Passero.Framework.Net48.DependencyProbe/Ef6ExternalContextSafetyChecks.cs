using System;
using System.Data;
using DbContext = System.Data.Entity.DbContext;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using System.Threading.Tasks;
using Passero.Framework.Base;

/// <summary>
/// EF6/.NET Framework 4.8 external contexts. Offline checks never contact SQL;
/// native transaction checks run only when the existing pubs smoke is configured.
/// </summary>
internal static class Ef6ExternalContextSafetyChecks
{
    private const string FakeSql =
        "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1";

    internal static void VerifyOffline()
    {
        var wrapper = ORMContextFactory.Create(ORMType.EntityFramework6, FakeSql);
        var original = wrapper.DbContextInstance;
        var first = new TrackingEf6Context(FakeSql);
        var second = new TrackingEf6Context(FakeSql);
        try
        {
            wrapper.SetDbContext(first);
            Check(ReferenceEquals(wrapper.DbContextInstance, first), "EF6 SetDbContext did not select external.");
            Check(ReferenceEquals(wrapper.GetDbContext<TrackingEf6Context>(), first), "EF6 GetDbContext mismatch.");
            Check(wrapper.SaveChanges() == 31 && first.SyncSaveCalls == 1,
                "EF6 SaveChanges used the wrapper instead of the external context.");
            Check(wrapper.SaveChangesAsync().GetAwaiter().GetResult() == 37 &&
                  first.AsyncSaveCalls == 1, "EF6 SaveChangesAsync did not use external.");

            ExpectArgument(() => wrapper.DbContextInstance = "invalid external context");
            ExpectArgument(() => wrapper.SetDbContext(new object()));
            Check(ReferenceEquals(wrapper.DbContextInstance, first),
                "Invalid EF6 external context unexpectedly cleared selection.");

            wrapper.SetDbContext(second);
            Check(first.Disposes == 0 && second.Disposes == 0,
                "Switching EF6 contexts disposed one owned by the caller.");

            wrapper.ResetDbContext();
            Check(ReferenceEquals(wrapper.DbContextInstance, original), "EF6 reset did not restore wrapper.");

            wrapper.SetDbContext(first);
            wrapper.DbContextInstance = original;
            Check(ReferenceEquals(wrapper.DbContextInstance, original), "Setting self did not reset EF6.");

            wrapper.SetDbContext(second);
            wrapper.Dispose();
            Check(first.Disposes == 0 && second.Disposes == 0,
                "EF6 wrapper disposed borrowed external context.");

            ExpectDisposed(() => wrapper.GetDbContext<DbContext>());
            Console.WriteLine("PASS net48 EF6 external context selection, SaveChanges and borrowed lifetime");
        }
        finally
        {
            wrapper.Dispose();
            first.Dispose();
            second.Dispose();
        }

        using (var plain = new BareConnection())
        {
            ExpectArgument(() => ORMContextFactory.Create(ORMType.EntityFramework6, plain));
            ExpectArgument(() => new PasseroEf6DbContext(plain));
            using (var dapper = ORMContextFactory.Create(ORMType.Dapper, plain))
                Check(ReferenceEquals(dapper.DbConnection, plain), "Dapper plain IDbConnection regression.");
        }
        Console.WriteLine("PASS net48 EF6 factory validates DbConnection compatibility");

        // EF6's Microsoft.Data.SqlClient provider requires explicit
        // registration in the host executable's App.config / web.config.
        // Do not mutate DbConfiguration globally from a shared library.
        var factory = DbProviderFactories.GetFactory("Microsoft.Data.SqlClient");
        Check(ReferenceEquals(factory, SqlClientFactory.Instance),
            "EF6 test host has not registered Microsoft.Data.SqlClient DbProviderFactory.");
        Console.WriteLine("PASS net48 Microsoft.Data.SqlClient provider factory registered");
    }

    internal static void VerifyNativeTransaction(string connectionString)
    {
        // Logs never include the connection string, server or credentials.
        // Stage-specific failures make the next regression actionable.
        string stage = "initialization";
        try
        {
        stage = "open borrowed connection / caller native transaction";
        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open();
            using (var external = new DbContext(connection, contextOwnsConnection: false))
            using (var adapter = ORMContextFactory.Create(ORMType.EntityFramework6, connection))
            {
                stage = "activate caller-owned EF6 DbContext";
                adapter.SetDbContext(external);
                stage = "begin caller-owned native EF6 transaction";
                using (var native = external.Database.BeginTransaction())
                {
                    stage = "inspect borrowed native transaction";
                    Check(ReferenceEquals(adapter.CurrentTransaction, native.UnderlyingTransaction),
                        "EF6 adapter does not expose caller's native transaction.");
                    stage = "reject nested EF6 transaction";
                    ExpectInvalid(() => adapter.BeginTransaction());
                    ExpectInvalid(() => adapter.CommitTransaction());
                    ExpectInvalid(() => adapter.RollbackTransaction());
                    ExpectInvalid(() => adapter.ResetDbContext());
                    Check(ReferenceEquals(external.Database.CurrentTransaction, native),
                        "EF6 adapter modified the caller-owned transaction.");
                    stage = "caller rolls back native EF6 transaction";
                    native.Rollback();
                }

                stage = "reset after caller rollback";
                adapter.ResetDbContext();
                Check(connection.State == ConnectionState.Open,
                    "EF6 reset closed the caller's connection.");
                adapter.SetDbContext(external);
                stage = "release adapter around borrowed EF6 context";
                adapter.Dispose();
                Check(connection.State == ConnectionState.Open,
                    "EF6 adapter disposal closed the borrowed SQL connection.");
                Check(ReferenceEquals(external.Database.Connection, connection),
                    "EF6 adapter disposed borrowed external DbContext.");
            }
            Console.WriteLine("PASS net48 EF6 caller-owned native transaction remains under caller control");
        }

        stage = "open borrowed connection / adapter native transaction";
        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open();
            using (var external = new DbContext(connection, contextOwnsConnection: false))
            {
                var adapter = ORMContextFactory.Create(ORMType.EntityFramework6, connection);
                adapter.SetDbContext(external);
                stage = "begin adapter-owned native EF6 transaction";
                adapter.BeginTransaction();
                ExpectInvalid(() => adapter.ResetDbContext());
                stage = "dispose adapter-owned native EF6 transaction";
                adapter.Dispose();
                Check(external.Database.CurrentTransaction == null,
                    "EF6 adapter-owned transaction remained after Dispose.");
                Check(connection.State == ConnectionState.Open,
                    "EF6 wrapper Dispose closed borrowed SQL connection.");
            }
            Console.WriteLine("PASS net48 EF6 adapter-owned native transaction disposed on adapter Dispose");
        }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "NET48 EF6 LIVE phase=" + stage + "; Exception=" + ex.GetType().FullName +
                "; Inner=" + (ex.InnerException == null ? "None" : ex.InnerException.GetType().FullName));
            throw;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void ExpectArgument(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("An invalid EF6 context/connection was accepted.");
    }

    private static void ExpectInvalid(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("An active EF6 transaction did not block unsafe operation.");
    }

    private static void ExpectDisposed(Action action)
    {
        try { action(); }
        catch (ObjectDisposedException) { return; }
        throw new InvalidOperationException("Disposed EF6 wrapper remained usable.");
    }

    private sealed class TrackingEf6Context : DbContext
    {
        public TrackingEf6Context(string connectionString) : base(connectionString) { }
        public int Disposes { get; private set; }
        public int SyncSaveCalls { get; private set; }
        public int AsyncSaveCalls { get; private set; }

        public override int SaveChanges()
        {
            SyncSaveCalls++;
            return 31;
        }

        public override Task<int> SaveChangesAsync()
        {
            AsyncSaveCalls++;
            return Task.FromResult(37);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposes++;
            base.Dispose(disposing);
        }
    }

    private sealed class BareConnection : IDbConnection
    {
        public string ConnectionString { get; set; }
        public int ConnectionTimeout => 0;
        public string Database => "unused";
        public ConnectionState State => ConnectionState.Closed;
        public IDbTransaction BeginTransaction() => throw new NotSupportedException();
        public IDbTransaction BeginTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        public void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public void Close() { }
        public IDbCommand CreateCommand() => throw new NotSupportedException();
        public void Open() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
