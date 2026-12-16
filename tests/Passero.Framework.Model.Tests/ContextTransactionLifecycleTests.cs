using System;
using System.Data;
using System.Threading.Tasks;
using Passero.Framework;
using Passero.Framework.Base;
using Xunit;
using LegacyDbContext = Passero.Framework.Base.DbContext;
using PasseroTransactionScope = Passero.Framework.TransactionScope;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Phase 7: transaction ownership and connection lifetime. Recording ADO.NET
/// implementations make these tests deterministic without SQL Server or Wisej UI.
/// </summary>
public sealed class ContextTransactionLifecycleTests
{
    [Fact]
    public void DapperRejectsNestedBeginWithoutLosingOriginalTransaction()
    {
        var connection = new RecordingConnection();
        using var context = new DapperDbContext(connection);
        var first = context.BeginTransaction();

        var exception = Assert.Throws<InvalidOperationException>(() => context.BeginTransaction());

        Assert.Contains("già attiva", exception.Message);
        Assert.Same(first, context.CurrentTransaction);
        Assert.Equal(1, connection.BeginCount);
        context.RollbackTransaction();
        var transaction = Assert.IsType<RecordingTransaction>(first);
        Assert.Equal(1, transaction.Rollbacks);
        Assert.Equal(1, transaction.Disposes);
        Assert.Null(context.CurrentTransaction);
    }

    [Fact]
    public async Task DapperAsyncBeginHasTheSameNestedTransactionGuard()
    {
        var connection = new RecordingConnection();
        using var context = new DapperDbContext(connection);
        var original = await context.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await context.BeginTransactionAsync();
        });
        Assert.Same(original, context.CurrentTransaction);
        Assert.Equal(1, connection.BeginCount);
        context.RollbackTransaction();
    }

    [Fact]
    public void DapperCommitClearsTransactionAndAllowsANewOne()
    {
        var connection = new RecordingConnection();
        using var context = new DapperDbContext(connection);
        var first = Assert.IsType<RecordingTransaction>(context.BeginTransaction());

        context.CommitTransaction();

        Assert.Equal(1, first.Commits);
        Assert.Equal(0, first.Rollbacks);
        Assert.Equal(1, first.Disposes);
        Assert.Null(context.CurrentTransaction);

        var next = context.BeginTransaction();
        Assert.NotSame(first, next);
        Assert.Equal(2, connection.BeginCount);
        context.RollbackTransaction();
    }

    [Fact]
    public void DapperDisposalExplicitlyRollsBackAndDoesNotDisposeBorrowedConnection()
    {
        var connection = new RecordingConnection();
        var context = new DapperDbContext(connection);
        var transaction = Assert.IsType<RecordingTransaction>(context.BeginTransaction());

        context.Dispose();
        context.Dispose();

        Assert.Equal(1, transaction.Rollbacks);
        Assert.Equal(1, transaction.Disposes);
        Assert.Null(context.CurrentTransaction);
        Assert.Equal(0, connection.Disposes);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Throws<ObjectDisposedException>(() => context.BeginTransaction());
    }

    [Fact]
    public void DapperDisposalReleasesOwnedConnectionOnlyOnce()
    {
        var connection = new RecordingConnection();
        var context = new DapperDbContext(connection, ownsConnection: true);
        context.BeginTransaction();

        context.Dispose();
        context.Dispose();

        Assert.Equal(1, connection.Disposes);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void LegacyContextPublishesAndClearsTransactionOnCommit()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };

        var begin = context.BeginTransaction();
        Assert.True(begin.Success, begin.ResultMessage);
        var transaction = Assert.IsType<RecordingTransaction>(context.DbTransaction);
        Assert.Equal(1, connection.BeginCount);
        Assert.Equal(ConnectionState.Open, connection.State);

        var commit = context.CommitTransaction();

        Assert.True(commit.Success, commit.ResultMessage);
        Assert.Equal(1, transaction.Commits);
        Assert.Equal(1, transaction.Disposes);
        Assert.Null(context.DbTransaction);
        Assert.False(context.CommitTransaction().Success);
    }

    [Fact]
    public void LegacyContextRejectsNestedBeginWithoutReplacingTheTransaction()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var original = context.DbTransaction;

        var second = context.BeginTransaction();

        Assert.False(second.Success);
        Assert.Equal(ExecutionResultCodes.Failed, second.ResultCode);
        Assert.Same(original, context.DbTransaction);
        Assert.Equal(1, connection.BeginCount);
        Assert.True(context.RollBackTransaction().Success);
    }

    [Fact]
    public void LegacyContextRollbackClearsTransactionAndAllowsReuse()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var first = Assert.IsType<RecordingTransaction>(context.DbTransaction);

        var rollback = context.RollBackTransaction();

        Assert.True(rollback.Success, rollback.ResultMessage);
        Assert.Equal(1, first.Rollbacks);
        Assert.Equal(1, first.Disposes);
        Assert.Null(context.DbTransaction);

        Assert.True(context.BeginTransaction().Success);
        Assert.Equal(2, connection.BeginCount);
        Assert.True(context.CommitTransaction().Success);
    }

    [Fact]
    public void LegacyContextWithoutConnectionReturnsFailureNotSuccess()
    {
        using var context = new LegacyDbContext();
        var result = context.BeginTransaction();

        Assert.False(result.Success);
        Assert.Equal(ExecutionResultCodes.Failed, result.ResultCode);
        Assert.Null(context.DbTransaction);
    }

    [Fact]
    public void LegacyContextFailedInitializationDoesNotClearRegistrationsOrExistingConnection()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext
        {
            DbConnection = connection,
            Provider = DatabaseProvider.PostgreSql,
            ConnectionString = "ignored"
        };
        context.ViewModels.Add("registered-view-model", null!);

        var result = context.Init();

        Assert.False(result.Success);
        Assert.Equal(ExecutionResultCodes.Failed, result.ResultCode);
        Assert.True(context.ViewModels.ContainsKey("registered-view-model"));
        Assert.Same(connection, context.DbConnection);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void LegacyContextPingRejectsNullConnectionStringWithoutThrowing()
    {
        using var context = new LegacyDbContext { ConnectionString = null! };

        var result = context.Ping(null!);

        Assert.False(result.Success);
        Assert.Equal(ExecutionResultCodes.Failed, result.ResultCode);
        Assert.Contains("ConnectionString", result.ResultMessage);
    }

    [Fact]
    public void LegacyContextDisposalRollsBackOwnedTransactionButLeavesBorrowedConnectionOpen()
    {
        var connection = new RecordingConnection();
        var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var transaction = Assert.IsType<RecordingTransaction>(context.DbTransaction);

        context.Dispose();
        context.Dispose();

        Assert.Equal(1, transaction.Rollbacks);
        Assert.Equal(1, transaction.Disposes);
        Assert.Null(context.DbTransaction);
        Assert.Null(context.DbConnection);
        Assert.Equal(0, connection.Disposes);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public void TransactionScopeDisposalRollsBackExactlyOnce()
    {
        var connection = new RecordingConnection();
        connection.Open();
        var scope = new PasseroTransactionScope(connection);
        var transaction = Assert.IsType<RecordingTransaction>(scope.Transaction);

        scope.Dispose();
        scope.Dispose();

        Assert.Equal(1, transaction.Rollbacks);
        Assert.Equal(0, transaction.Commits);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
        Assert.Throws<ObjectDisposedException>(() => scope.Commit());
    }

    [Fact]
    public void TransactionScopeCommitIsNotRepeatedOnDispose()
    {
        var connection = new RecordingConnection();
        connection.Open();
        using var scope = new PasseroTransactionScope(connection);
        var transaction = Assert.IsType<RecordingTransaction>(scope.Transaction);

        scope.Commit();

        Assert.Equal(1, transaction.Commits);
        Assert.Throws<InvalidOperationException>(() => scope.Commit());
        Assert.Throws<InvalidOperationException>(() => scope.Rollback());

        scope.Dispose();
        Assert.Equal(0, transaction.Rollbacks);
        Assert.Equal(1, transaction.Disposes);
    }

    [Fact]
    public void TransactionScopeRejectsNullConnection()
        => Assert.Throws<ArgumentNullException>(() => new PasseroTransactionScope(null!));


    [Fact]
    public void LegacyInitReplacesBorrowedConnectionWithoutClosingIt()
    {
        var borrowed = new RecordingConnection();
        borrowed.Open();
        var created = new RecordingConnection();
        using var context = new RecordingLegacyContext { DbConnection = borrowed, NextConnection = created };

        var result = context.Init("fake-connection");

        Assert.True(result.Success, result.ResultMessage);
        Assert.Same(created, context.DbConnection);
        Assert.True(context.OwnsDbConnection);
        Assert.Equal(0, borrowed.Disposes);
        Assert.Equal(0, borrowed.Closes);
        Assert.Equal(ConnectionState.Open, borrowed.State);

        context.Dispose();
        Assert.Equal(1, created.Disposes);
        Assert.Equal(0, borrowed.Disposes);
    }

    [Fact]
    public void LegacyOwnedConnectionsAreReleasedWhenReinitializing()
    {
        var first = new RecordingConnection();
        var second = new RecordingConnection();
        using var context = new RecordingLegacyContext { NextConnection = first };
        Assert.True(context.Init("fake-connection").Success);

        context.NextConnection = second;
        Assert.True(context.Init("fake-connection").Success);

        Assert.Equal(1, first.Disposes);
        Assert.True(first.Closes >= 1);
        Assert.Same(second, context.DbConnection);
        context.Dispose();
        context.Dispose();
        Assert.Equal(1, second.Disposes);
    }

    [Fact]
    public void ReplacingOwnedConnectionWithBorrowedReleasesOnlyTheOwnedOne()
    {
        var owned = new RecordingConnection();
        var borrowed = new RecordingConnection();
        using var context = new RecordingLegacyContext { NextConnection = owned };
        Assert.True(context.Init("fake-connection").Success);

        context.DbConnection = borrowed;
        Assert.False(context.OwnsDbConnection);
        Assert.Equal(1, owned.Disposes);
        context.Dispose();
        Assert.Equal(0, borrowed.Disposes);
    }

    [Fact]
    public void LegacyInitFailurePreservesBorrowedConnectionAndDisposesCandidate()
    {
        var borrowed = new RecordingConnection();
        borrowed.Open();
        var failed = new RecordingConnection { ThrowOnOpen = true };
        using var context = new RecordingLegacyContext { DbConnection = borrowed, NextConnection = failed };

        var result = context.Init("fake-connection");

        Assert.False(result.Success);
        Assert.Same(borrowed, context.DbConnection);
        Assert.False(context.OwnsDbConnection);
        Assert.Equal(0, borrowed.Disposes);
        Assert.Equal(1, failed.Disposes);
    }

    [Fact]
    public void LegacyCannotReplaceConnectionDuringOwnedTransaction()
    {
        var first = new RecordingConnection();
        var replacement = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = first };
        Assert.True(context.BeginTransaction().Success);

        Assert.Throws<InvalidOperationException>(() => context.DbConnection = replacement);
        Assert.Same(first, context.DbConnection);
        Assert.Equal(0, first.Disposes);
        Assert.True(context.RollBackTransaction().Success);
        Assert.Equal(0, replacement.Disposes);
    }

    [Fact]
    public void LegacyRejectsReplacementOfOwnedTransaction()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var original = context.DbTransaction;
        var replacement = new RecordingTransaction(connection, IsolationLevel.ReadCommitted);

        Assert.Throws<InvalidOperationException>(() => context.DbTransaction = replacement);
        Assert.Same(original, context.DbTransaction);
        Assert.True(context.RollBackTransaction().Success);
        Assert.Equal(0, replacement.Disposes);
    }

    [Fact]
    public void LegacyBorrowedTransactionIsNeverCompletedOrDisposedByContext()
    {
        var connection = new RecordingConnection();
        connection.Open();
        var transaction = Assert.IsType<RecordingTransaction>(connection.BeginTransaction());
        var context = new LegacyDbContext { DbConnection = connection, DbTransaction = transaction };

        Assert.False(context.OwnsDbTransaction);
        Assert.False(context.CommitTransaction().Success);
        Assert.False(context.RollBackTransaction().Success);
        Assert.Same(transaction, context.DbTransaction);
        Assert.Equal(0, transaction.Commits);
        Assert.Equal(0, transaction.Rollbacks);

        context.Dispose();
        Assert.Equal(0, transaction.Disposes);
        Assert.Equal(0, transaction.Rollbacks);
        Assert.Equal(0, connection.Disposes);
        transaction.Rollback();
        transaction.Dispose();
    }

    [Fact]
    public void LegacyUseAfterDisposeCannotAcquireOrSwapConnection()
    {
        var connection = new RecordingConnection();
        var context = new LegacyDbContext { DbConnection = connection };
        context.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            context.DbConnection = new RecordingConnection());
        var begin = context.BeginTransaction();
        Assert.False(begin.Success);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void DapperDoesNotSilentlyAcceptAnUnsupportedExternalContext()
    {
        using var context = new DapperDbContext(new RecordingConnection());
        Assert.Throws<NotSupportedException>(() => context.DbContextInstance = new object());
    }

    [Fact]
    public void DapperRejectsUseAfterDisposalWithoutTouchingBorrowedConnection()
    {
        var connection = new RecordingConnection();
        var context = new DapperDbContext(connection);
        context.Dispose();

        Assert.Throws<ObjectDisposedException>(() => _ = context.DbConnection);
        Assert.Throws<ObjectDisposedException>(() => context.SaveChanges());
        Assert.Throws<ObjectDisposedException>(() => context.ExecuteSql("DELETE FROM Fake"));
        Assert.Throws<ObjectDisposedException>(() => context.SqlQuery<object>("SELECT 1"));
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void DapperBeginFailureDoesNotDisposeBorrowedConnection()
    {
        var connection = new RecordingConnection { ThrowOnBegin = true };
        using var context = new DapperDbContext(connection);

        Assert.Throws<InvalidOperationException>(() => context.BeginTransaction());
        Assert.Null(context.CurrentTransaction);
        Assert.Equal(0, connection.Disposes);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public void LegacyFailedCommitReportsErrorAndReleasesOnlyItsTransaction()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var transaction = Assert.IsType<RecordingTransaction>(context.DbTransaction);
        transaction.ThrowOnCommit = true;

        var result = context.CommitTransaction();

        Assert.False(result.Success);
        Assert.Equal(ExecutionResultCodes.Failed, result.ResultCode);
        Assert.Null(context.DbTransaction);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void LegacyFailedRollbackReportsErrorAndReleasesOnlyItsTransaction()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var transaction = Assert.IsType<RecordingTransaction>(context.DbTransaction);
        transaction.ThrowOnRollback = true;

        var result = context.RollBackTransaction();

        Assert.False(result.Success);
        Assert.Null(context.DbTransaction);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void LegacyFailedTransactionDisposalReturnsAnExecutionFailure()
    {
        var connection = new RecordingConnection();
        using var context = new LegacyDbContext { DbConnection = connection };
        Assert.True(context.BeginTransaction().Success);
        var transaction = Assert.IsType<RecordingTransaction>(context.DbTransaction);
        transaction.ThrowOnDispose = true;

        var result = context.CommitTransaction();

        Assert.False(result.Success);
        Assert.Null(context.DbTransaction);
        Assert.Equal(1, transaction.Commits);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void DapperFailedCommitClearsOwnedTransactionButKeepsBorrowedConnection()
    {
        var connection = new RecordingConnection();
        using var context = new DapperDbContext(connection);
        var transaction = Assert.IsType<RecordingTransaction>(context.BeginTransaction());
        transaction.ThrowOnCommit = true;

        Assert.Throws<InvalidOperationException>(() => context.CommitTransaction());

        Assert.Null(context.CurrentTransaction);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void DapperDisposeReleasesOwnedTransactionEvenIfRollbackFails()
    {
        var connection = new RecordingConnection();
        var context = new DapperDbContext(connection);
        var transaction = Assert.IsType<RecordingTransaction>(context.BeginTransaction());
        transaction.ThrowOnRollback = true;

        context.Dispose();

        Assert.Null(context.CurrentTransaction);
        Assert.Equal(1, transaction.Disposes);
        Assert.Equal(0, connection.Disposes);
    }

    [Fact]
    public void FactoryDapperWithExternalConnectionBorrowsIt()
    {
        var connection = new RecordingConnection();
        using (var context = ORMContextFactory.Create(ORMType.Dapper, connection))
        {
            Assert.IsType<DapperDbContext>(context);
            Assert.Same(connection, context.DbConnection);
            context.BeginTransaction();
        }

        Assert.Equal(0, connection.Disposes);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    private sealed class RecordingLegacyContext : LegacyDbContext
    {
        public RecordingConnection NextConnection { get; set; } = new RecordingConnection();

        protected override IDbConnection CreateDbConnection(string connectionString)
            => NextConnection;
    }

    private sealed class RecordingConnection : IDbConnection
    {
        public string ConnectionString { get; set; } = "";
        public int ConnectionTimeout => 0;
        public string Database => "fake";
        public ConnectionState State { get; private set; } = ConnectionState.Closed;
        public int BeginCount { get; private set; }
        public int Disposes { get; private set; }
        public int Closes { get; private set; }
        public bool ThrowOnOpen { get; set; }
        public bool ThrowOnBegin { get; set; }

        public IDbTransaction BeginTransaction()
            => BeginTransaction(IsolationLevel.ReadCommitted);

        public IDbTransaction BeginTransaction(IsolationLevel isolationLevel)
        {
            if (State != ConnectionState.Open)
                throw new InvalidOperationException("Connection must be open");
            if (ThrowOnBegin)
                throw new InvalidOperationException("Simulated BeginTransaction failure");
            BeginCount++;
            return new RecordingTransaction(this, isolationLevel);
        }

        public void Open()
        {
            if (ThrowOnOpen)
                throw new InvalidOperationException("Simulated Open failure");
            State = ConnectionState.Open;
        }

        public void Close()
        {
            Closes++;
            State = ConnectionState.Closed;
        }
        public void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public IDbCommand CreateCommand() => throw new NotSupportedException();
        public void Dispose()
        {
            Disposes++;
            Close();
        }
    }

    private sealed class RecordingTransaction : IDbTransaction
    {
        public RecordingTransaction(RecordingConnection connection, IsolationLevel isolationLevel)
        {
            Connection = connection;
            IsolationLevel = isolationLevel;
        }

        public IDbConnection Connection { get; }
        public IsolationLevel IsolationLevel { get; }
        public int Commits { get; private set; }
        public int Rollbacks { get; private set; }
        public int Disposes { get; private set; }
        public bool ThrowOnCommit { get; set; }
        public bool ThrowOnRollback { get; set; }
        public bool ThrowOnDispose { get; set; }

        public void Commit()
        {
            if (Disposes > 0)
                throw new ObjectDisposedException(nameof(RecordingTransaction));
            Commits++;
            if (ThrowOnCommit)
                throw new InvalidOperationException("Simulated Commit failure");
        }

        public void Rollback()
        {
            if (Disposes > 0)
                throw new ObjectDisposedException(nameof(RecordingTransaction));
            Rollbacks++;
            if (ThrowOnRollback)
                throw new InvalidOperationException("Simulated Rollback failure");
        }

        public void Dispose()
        {
            Disposes++;
            if (ThrowOnDispose)
                throw new InvalidOperationException("Simulated transaction disposal failure");
        }
    }
}
