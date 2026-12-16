using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Passero.Framework;
using Passero.Framework.Base;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// EF repository state and transaction contract. A recording DbContext is
/// sufficient to verify that no unrelated row or snapshot is selected/accepted.
/// Database-level tests additionally run in a SQL Server temporary table.
/// </summary>
public sealed class EfRepositoryStateSafetyTests
{
    private static (EfRepository<Author> repo, RecordingContext context, Author first, Author second)
        CreateTwoRows()
    {
        var context = new RecordingContext();
        var repo = new EfRepository<Author>(context);
        var first = new Author { au_id = "A", au_fname = "original A" };
        var second = new Author { au_id = "B", au_fname = "original B" };
        repo.ModelItems = new List<Author> { first, second };
        repo.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A", au_fname = "original A" },
            new Author { au_id = "B", au_fname = "original B" }
        };
        repo.CurrentModelItemIndex = 0;
        repo.ModelItem = first;
        repo.ModelItemShadow = new Author { au_id = "A", au_fname = "original A" };
        return (repo, context, first, second);
    }

    [Fact]
    public void UpdatingChangedRowReplacesItsShadowWithoutGrowingCollection()
    {
        var (repo, context, first, second) = CreateTwoRows();
        first.au_fname = "edited A";
        var result = repo.UpdateItem(first);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(1, context.SaveCalls);
        Assert.Equal(1, context.Commits);
        Assert.Equal(2, repo.ModelItems.Count);
        Assert.Equal(2, repo.ModelItemsShadow.Count);
        Assert.Equal("edited A", repo.ModelItemsShadow[0].au_fname);
        Assert.Equal("original B", repo.ModelItemsShadow[1].au_fname);
        Assert.NotSame(first, repo.ModelItemsShadow[0]);
        Assert.Same(first, repo.ModelItem);
        Assert.Equal(0, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void UpdatingDetachedRowUsesItsKeyWithoutChangingOtherSelection()
    {
        var (repo, _, first, _) = CreateTwoRows();
        var updated = new Author { au_id = "B", au_fname = "updated B" };

        var result = repo.UpdateItem(updated);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(2, repo.ModelItems.Count);
        Assert.Equal(2, repo.ModelItemsShadow.Count);
        Assert.Same(updated, repo.ModelItems[1]);
        Assert.Equal("updated B", repo.ModelItemsShadow[1].au_fname);
        Assert.Same(first, repo.ModelItem);
        Assert.Equal("original A", repo.ModelItemShadow.au_fname);
        Assert.Equal(0, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void UpdatingDetachedRowNotInResultSetDoesNotInsertUnrequestedRow()
    {
        var (repo, _, first, _) = CreateTwoRows();
        var updated = new Author { au_id = "C", au_fname = "unrelated" };

        var result = repo.UpdateItem(updated);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(new[] { "A", "B" }, repo.ModelItems.Select(x => x.au_id));
        Assert.Equal(2, repo.ModelItemsShadow.Count);
        Assert.Same(first, repo.ModelItem);
    }

    [Fact]
    public void BatchSubsetKeepsTrackedCollectionAndRefreshesOnlyUpdatedShadow()
    {
        var (repo, _, first, _) = CreateTwoRows();
        var updated = new Author { au_id = "B", au_fname = "batch edit" };

        var result = repo.UpdateItemsEx(new[] { updated },
            new[] { new Author { au_id = "B", au_fname = "original B" } });

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(2, repo.ModelItems.Count);
        Assert.Equal(2, repo.ModelItemsShadow.Count);
        Assert.Same(first, repo.ModelItems[0]);
        Assert.Equal("original A", repo.ModelItemsShadow[0].au_fname);
        Assert.Same(updated, repo.ModelItems[1]);
        Assert.Equal("batch edit", repo.ModelItemsShadow[1].au_fname);
        Assert.Same(first, repo.ModelItem);
    }

    [Fact]
    public void DeletingDetachedEntityMatchesKeyAndReindexesSelection()
    {
        var (repo, _, _, second) = CreateTwoRows();
        repo.CurrentModelItemIndex = 1;
        repo.ModelItem = second;
        repo.ModelItemShadow = new Author { au_id = "B", au_fname = "original B" };

        var result = repo.DeleteItem(new Author { au_id = "A", au_fname = "other value" });

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal("B", Assert.Single(repo.ModelItems).au_id);
        Assert.Equal("B", Assert.Single(repo.ModelItemsShadow).au_id);
        Assert.Equal(0, repo.CurrentModelItemIndex);
        Assert.Same(second, repo.ModelItem);
        Assert.Equal("B", repo.ModelItemShadow.au_id);
    }

    [Fact]
    public void UnenlistedTransactionFailsBeforeTrackingOrWriting()
    {
        var (repo, context, first, _) = CreateTwoRows();
        first.au_fname = "local edit";
        var foreign = new RecordingTransaction();

        var result = repo.UpdateItem(first, foreign);

        Assert.False(result.Success);
        Assert.Contains("DbContext", result.ResultMessage);
        Assert.Equal(0, context.MarkModifiedCalls);
        Assert.Equal(0, context.SaveCalls);
        Assert.Equal("original A", repo.ModelItemsShadow[0].au_fname);
    }

    [Fact]
    public void DbTransactionPropertyCannotSilentlyBypassEfTransaction()
    {
        var (repo, context, first, _) = CreateTwoRows();
        first.au_fname = "local edit";
        repo.DbTransaction = new RecordingTransaction();

        var result = repo.UpdateItem(first);

        Assert.False(result.Success);
        Assert.Equal(0, context.SaveCalls);
        Assert.Equal(0, context.BeginCalls);
    }

    [Fact]
    public void ContextTransactionIsNotCommittedOrAcceptedPrematurely()
    {
        var (repo, context, first, _) = CreateTwoRows();
        first.au_fname = "not yet committed";
        var tx = context.BeginTransaction();

        var result = repo.UpdateItem(first, tx);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(1, context.SaveCalls);
        Assert.Equal(0, context.Commits);
        Assert.Equal("original A", repo.ModelItemsShadow[0].au_fname);
        Assert.Contains("commit o rollback", result.ResultMessage);
        context.RollbackTransaction();
        Assert.Equal(1, context.Rollbacks);
    }

    [Fact]
    public async Task AsyncUpdateRejectsForeignTransactionAndKeepsSnapshots()
    {
        var (repo, context, first, _) = CreateTwoRows();
        first.au_fname = "edited A";

        var result = await repo.UpdateItemAsync(first, new RecordingTransaction());

        Assert.False(result.Success);
        Assert.Equal(0, context.SaveCalls);
        Assert.Equal("original A", repo.ModelItemsShadow[0].au_fname);
    }

    [Fact]
    public async Task AsyncBatchRefreshesTrackedShadowsAfterOwnedCommit()
    {
        var (repo, context, first, second) = CreateTwoRows();
        second.au_fname = "edited B";

        var result = await repo.UpdateItemsExAsync(new[] { second });

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(1, context.Commits);
        Assert.Equal("edited B", repo.ModelItemsShadow[1].au_fname);
        Assert.Equal("original A", repo.ModelItemsShadow[0].au_fname);
        Assert.Same(first, repo.ModelItem);
    }

    [Fact]
    public void EmptyQueryClearsStaleEfSnapshotsAndSelection()
    {
        var (repo, _, _, _) = CreateTwoRows();

        var result = repo.GetItems(query => query.Where(row => false));

        Assert.True(result.Success, result.ResultMessage);
        Assert.Empty(repo.ModelItems);
        Assert.Empty(repo.ModelItemsShadow);
        Assert.Equal(-1, repo.CurrentModelItemIndex);
        Assert.Null(repo.ModelItem);
        Assert.Null(repo.ModelItemShadow);
    }

    [Fact]
    public void FailedEfQueryReportsFailureAndPreservesPreviousSelection()
    {
        var (repo, _, first, _) = CreateTwoRows();

        var result = repo.GetItems(_ =>
            throw new InvalidOperationException("Deliberate invalid query"));

        Assert.False(result.Success);
        Assert.Contains("Deliberate invalid query", result.ResultMessage);
        Assert.False(repo.LastExecutionResult.Success);
        Assert.Same(first, repo.ModelItem);
        Assert.Equal(0, repo.CurrentModelItemIndex);
        Assert.Equal(2, repo.ModelItems.Count);
        Assert.Equal(2, repo.ModelItemsShadow.Count);
    }

    [Fact]
    public void BatchInsertSelectsLastInsertedEntityAndAlignedSnapshot()
    {
        var (repo, context, _, _) = CreateTwoRows();
        var third = new Author { au_id = "C", au_fname = "third" };
        var fourth = new Author { au_id = "D", au_fname = "fourth" };

        var result = repo.InsertItems(new[] { third, fourth });

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(4, repo.ModelItems.Count);
        Assert.Equal(4, repo.ModelItemsShadow.Count);
        Assert.Equal(3, repo.CurrentModelItemIndex);
        Assert.Same(fourth, repo.ModelItem);
        Assert.Equal("D", repo.ModelItemShadow.au_id);
        Assert.Equal(1, context.Commits);
    }

    private sealed class RecordingTransaction : IDbTransaction
    {
        public IDbConnection Connection => null!;
        public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        public void Commit() { }
        public void Rollback() { }
        public void Dispose() { }
    }

    private sealed class RecordingContext : IPasseroDbContext
    {
        private RecordingTransaction? _transaction;
        public int SaveCalls { get; private set; }
        public int BeginCalls { get; private set; }
        public int MarkModifiedCalls { get; private set; }
        public int Commits { get; private set; }
        public int Rollbacks { get; private set; }

        public ORMType ORMType { get; set; } = ORMType.EntityFrameworkCore;
        public IDbConnection DbConnection => null!;
        public IDbTransaction? CurrentTransaction => _transaction;
        public object DbContextInstance { get => this; set => throw new NotSupportedException(); }

        public int SaveChanges() { SaveCalls++; return 1; }
        public Task<int> SaveChangesAsync() => Task.FromResult(SaveChanges());

        public IDbTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
        {
            if (_transaction != null) throw new InvalidOperationException("Already in a transaction");
            BeginCalls++;
            return _transaction = new RecordingTransaction();
        }

        public Task<IDbTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
            => Task.FromResult(BeginTransaction(isolationLevel));

        public void CommitTransaction()
        {
            if (_transaction == null) throw new InvalidOperationException("No transaction");
            Commits++;
            _transaction = null;
        }

        public void RollbackTransaction()
        {
            if (_transaction == null) throw new InvalidOperationException("No transaction");
            Rollbacks++;
            _transaction = null;
        }

        public void MarkModified<T>(T entity) where T : class { MarkModifiedCalls++; }
        public void Add<T>(T entity) where T : class { }
        public void AddRange<T>(IEnumerable<T> entities) where T : class { }
        public void Remove<T>(T entity) where T : class { }
        public void RemoveRange<T>(IEnumerable<T> entities) where T : class { }
        public IQueryable<T> Set<T>() where T : class => new List<T>().AsQueryable();
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query) where T : class
            => Task.FromResult(query.ToList());
        public int ExecuteSql(string sql, params object[] parameters) => throw new NotSupportedException();
        public Task<int> ExecuteSqlAsync(string sql, params object[] parameters) => throw new NotSupportedException();
        public IEnumerable<T> SqlQuery<T>(string sql, params object[] parameters) where T : class
            => throw new NotSupportedException();
        public void EnsureConnectionOpen() { }
        public TContext GetDbContext<TContext>() where TContext : class => (TContext)(object)this;
        public void SetDbContext<TContext>(TContext context) where TContext : class
            => throw new NotSupportedException();
        public PasseroEntityState GetEntityState<T>(T entity) where T : class => PasseroEntityState.Unchanged;
        public void SetEntityState<T>(T entity, PasseroEntityState state) where T : class { }
        public void Attach<T>(T entity) where T : class { }
        public void Detach<T>(T entity) where T : class { }
        public Task ReloadAsync<T>(T entity) where T : class => Task.CompletedTask;
        public void DiscardChanges<T>(T entity) where T : class { }
        public bool HasChanges() => false;
        public IReadOnlyList<PasseroEntityEntry> GetChangedEntities() => Array.Empty<PasseroEntityEntry>();
        public void ResetDbContext() { }
        public void Dispose() { }
    }
}
