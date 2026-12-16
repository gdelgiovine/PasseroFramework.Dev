using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using DbContext = Microsoft.EntityFrameworkCore.DbContext;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Phase 10: EF Core external context lifetime without a live database.
/// Native SQL transactions have separate rollback-only LIVE probes.
/// </summary>
public sealed class EfExternalContextSafetyTests
{
    private const string FakeSql =
        "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1";

    private static IPasseroDbContext NewWrapper() =>
        ORMContextFactory.Create(ORMType.EntityFrameworkCore, FakeSql);

    private static TrackingExternalContext NewExternal() => new TrackingExternalContext(
        new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder().UseSqlServer(FakeSql).Options);

    [Fact]
    public void SetDbContextAndResetRestoreTheInternalContextWithoutDisposingExternal()
    {
        using var wrapper = NewWrapper();
        var original = wrapper.DbContextInstance;
        using var external = NewExternal();

        wrapper.SetDbContext(external);
        Assert.Same(external, wrapper.DbContextInstance);
        Assert.Same(external, wrapper.GetDbContext<TrackingExternalContext>());
        wrapper.ResetDbContext();

        Assert.Same(original, wrapper.DbContextInstance);
        Assert.Equal(0, external.DisposalCount);
    }

    [Fact]
    public void DbContextInstanceSetterRejectsInvalidTypeWithoutDroppingExternalContext()
    {
        using var wrapper = NewWrapper();
        using var external = NewExternal();
        wrapper.DbContextInstance = external;

        Assert.Throws<ArgumentException>(() => wrapper.DbContextInstance = "not a DbContext");
        Assert.Same(external, wrapper.DbContextInstance);
        Assert.Throws<ArgumentException>(() => wrapper.SetDbContext(new object()));
        Assert.Same(external, wrapper.GetDbContext<TrackingExternalContext>());
    }

    [Fact]
    public void SettingWrapperAsDbContextInstanceIsEquivalentToReset()
    {
        using var wrapper = NewWrapper();
        var original = wrapper.DbContextInstance;
        using var external = NewExternal();
        wrapper.SetDbContext(external);
        wrapper.DbContextInstance = original;
        Assert.Same(original, wrapper.DbContextInstance);
    }

    [Fact]
    public void SwitchingBetweenExternalContextsDoesNotDisposeEitherOne()
    {
        using var wrapper = NewWrapper();
        using var first = NewExternal();
        using var second = NewExternal();

        wrapper.SetDbContext(first);
        wrapper.SetDbContext(second);
        Assert.Same(second, wrapper.DbContextInstance);
        Assert.Equal(0, first.DisposalCount);
        Assert.Equal(0, second.DisposalCount);
    }

    [Fact]
    public void DisposingWrapperDoesNotDisposeBorrowedExternalContext()
    {
        var wrapper = NewWrapper();
        using var external = NewExternal();
        wrapper.SetDbContext(external);
        wrapper.Dispose();
        wrapper.Dispose();

        Assert.Equal(0, external.DisposalCount);
        Assert.NotNull(external.Database.GetDbConnection());
        Assert.Throws<ObjectDisposedException>(() => wrapper.GetDbContext<DbContext>());
        Assert.Throws<ObjectDisposedException>(() => wrapper.SetDbContext(external));
    }

    [Fact]
    public async Task DisposingWrapperAsynchronouslyDoesNotDisposeBorrowedExternalContext()
    {
        var wrapper = NewWrapper();
        using var external = NewExternal();
        wrapper.SetDbContext(external);

        // EF Core context implements IAsyncDisposable as well as IDisposable.
        await ((IAsyncDisposable)wrapper).DisposeAsync();

        Assert.Equal(0, external.DisposalCount);
        Assert.Throws<ObjectDisposedException>(() => wrapper.ResetDbContext());
    }

    [Fact]
    public void SynchronousSaveChangesDelegatesToSelectedExternalContext()
    {
        using var wrapper = NewWrapper();
        using var external = NewExternal();
        external.SyncSaveResult = 17;
        wrapper.SetDbContext(external);

        Assert.Equal(17, wrapper.SaveChanges());
        Assert.Equal(1, external.SyncSaveCount);
    }

    [Fact]
    public async Task AsynchronousSaveChangesDelegatesToSelectedExternalContext()
    {
        using var wrapper = NewWrapper();
        using var external = NewExternal();
        external.AsyncSaveResult = 23;
        wrapper.SetDbContext(external);

        Assert.Equal(23, await wrapper.SaveChangesAsync());
        Assert.Equal(1, external.AsyncSaveCount);
    }

    [Fact]
    public void EfCoreFactoryBorrowsExistingDbConnection()
    {
        var connection = new RecordingDbConnection();
        var wrapper = ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection);
        Assert.Same(connection, wrapper.DbConnection);
        wrapper.Dispose();

        Assert.Equal(0, connection.DisposeCount);
    }

    [Fact]
    public void EfCoreFactoryRejectsNonDbConnectionWithClearArgumentError()
    {
        using var connection = new BareConnection();
        var ex = Assert.Throws<ArgumentException>(() =>
            ORMContextFactory.Create(ORMType.EntityFrameworkCore, connection));
        Assert.Contains("DbConnection", ex.Message);
    }

    [Fact]
    public void DapperFactoryStillAcceptsPlainIDbConnection()
    {
        using var connection = new BareConnection();
        using var wrapper = ORMContextFactory.Create(ORMType.Dapper, connection);
        Assert.Same(connection, wrapper.DbConnection);
    }

    private sealed class TrackingExternalContext : DbContext
    {
        public TrackingExternalContext(DbContextOptions options) : base(options) { }

        public int DisposalCount { get; private set; }
        public int SyncSaveCount { get; private set; }
        public int AsyncSaveCount { get; private set; }
        public int SyncSaveResult { get; set; }
        public int AsyncSaveResult { get; set; }

        public override int SaveChanges()
        {
            SyncSaveCount++;
            return SyncSaveResult;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            AsyncSaveCount++;
            return Task.FromResult(AsyncSaveResult);
        }

        public override void Dispose()
        {
            DisposalCount++;
            base.Dispose();
        }
    }

    private sealed class RecordingDbConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        public int DisposeCount { get; private set; }
        public override string ConnectionString { get; set; } = "";
        public override string Database => "test";
        public override string DataSource => "test";
        public override string ServerVersion => "0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public override void Open() => _state = ConnectionState.Open;
        public override void Close() => _state = ConnectionState.Closed;
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeCount++;
            base.Dispose(disposing);
        }
    }

    private sealed class BareConnection : IDbConnection
    {
        public string ConnectionString { get; set; } = "";
        public int ConnectionTimeout => 0;
        public string Database => "test";
        public ConnectionState State => ConnectionState.Closed;
        public IDbTransaction BeginTransaction() => throw new NotSupportedException();
        public IDbTransaction BeginTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();
        public void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public void Close() { }
        public IDbCommand CreateCommand() => throw new NotSupportedException();
        public void Open() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
