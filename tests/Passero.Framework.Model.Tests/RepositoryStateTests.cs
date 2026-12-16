using Passero.Framework;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Regressioni della gestione del modello corrente, navigazione e snapshot.
/// </summary>
public sealed class RepositoryStateTests
{
    [Fact]
    public void CurrentIndexSelectsCorrectModel()
    {
        using var repo = new Repository<Author>();
        var first = new Author { au_id = "A" };
        var second = new Author { au_id = "B" };
        repo.ModelItems = new List<Author> { first, second };

        repo.CurrentModelItemIndex = 1;
        Assert.Same(second, repo.ModelItem);
        Assert.Equal(1, repo.CurrentModelItemIndex);

        repo.CurrentModelItemIndex = -1;
        Assert.Null(repo.ModelItem);
        Assert.Equal(-1, repo.CurrentModelItemIndex);
    }

    [Fact]
    public async Task MissingCurrentModelRetainsMutationValidation()
    {
        using var repo = new Repository<Author>();
        repo.CurrentModelItemIndex = -1;

        Assert.Contains("Nessun modello da inserire", Assert.Throws<InvalidOperationException>(() => repo.InsertItem()).Message);
        Assert.Contains("Nessun modello da aggiornare", Assert.Throws<InvalidOperationException>(() => repo.UpdateItem()).Message);
        Assert.Contains("Nessun modello da eliminare", Assert.Throws<InvalidOperationException>(() => repo.DeleteItem()).Message);
        Assert.Contains("Nessun modello da inserire", (await Assert.ThrowsAsync<InvalidOperationException>(() => repo.InsertItemAsync())).Message);
        Assert.Contains("Nessun modello da aggiornare", (await Assert.ThrowsAsync<InvalidOperationException>(() => repo.UpdateItemAsync())).Message);
        Assert.Contains("Nessun modello da eliminare", (await Assert.ThrowsAsync<InvalidOperationException>(() => repo.DeleteItemAsync())).Message);
        Assert.Null(repo.GetCurrentItem());
        Assert.Null(repo.GetModelItemClone());
    }

    [Fact]
    public void CurrentIndexOutsideCollectionIsRejectedWithoutStateCorruption()
    {
        using var repo = new Repository<Author>();
        var first = new Author { au_id = "A" };
        repo.ModelItems = new List<Author> { first };
        repo.CurrentModelItemIndex = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.CurrentModelItemIndex = 2);
        Assert.Same(first, repo.ModelItem);
        Assert.Equal(0, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void UndoChangesRestoresIndependentSnapshotAndReturnsTrue()
    {
        using var repo = new Repository<Author>();
        repo.ModelItem = new Author { au_id = "A", au_fname = "Modified" };
        repo.ModelItemShadow = new Author { au_id = "A", au_fname = "Original" };

        Assert.True(repo.UndoChanges());
        Assert.Equal("Original", repo.ModelItem!.au_fname);
        Assert.NotSame(repo.ModelItem, repo.ModelItemShadow);

        repo.ModelItem.au_fname = "Later";
        Assert.Equal("Original", repo.ModelItemShadow!.au_fname);
    }

    [Fact]
    public void MovingToSecondRecordSelectsMatchingShadow()
    {
        using var repo = new Repository<Author>();
        var first = new Author { au_id = "A", au_fname = "First" };
        var second = new Author { au_id = "B", au_fname = "Second" };
        repo.ModelItems = new List<Author> { first, second };
        repo.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A", au_fname = "First snapshot" },
            new Author { au_id = "B", au_fname = "Second snapshot" }
        };
        repo.ModelItem = first;
        repo.ModelItemShadow = new Author { au_id = "A" };

        repo.MoveAtItem(1);
        Assert.Same(second, repo.ModelItem);
        Assert.Equal("B", repo.ModelItemShadow!.au_id);
        Assert.Equal("Second snapshot", repo.ModelItemShadow.au_fname);
        Assert.NotSame(repo.ModelItemShadow, repo.ModelItemsShadow[1]);

        repo.ModelItem!.au_fname = "Modified";
        Assert.Equal("Second snapshot", repo.ModelItemShadow.au_fname);
    }

    [Fact]
    public void ResetModelItemsClearsSelectionAndSnapshots()
    {
        using var repo = new Repository<Author>();
        var row = new Author { au_id = "A" };
        repo.ModelItems = new List<Author> { row };
        repo.ModelItemsShadow = new List<Author> { new Author { au_id = "A" } };
        repo.ModelItem = row;
        repo.ModelItemShadow = new Author { au_id = "A" };
        repo.CurrentModelItemIndex = 0;

        repo.ResetModelItems();

        Assert.Empty(repo.ModelItems!);
        Assert.Empty(repo.ModelItemsShadow);
        Assert.Null(repo.ModelItem);
        Assert.Null(repo.ModelItemShadow);
        Assert.Null(repo.GetCurrentItem());
        Assert.Equal(-1, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void InvalidIndexAccessReturnsFailedResult()
    {
        using var repo = new Repository<Author>();
        repo.ModelItems = new List<Author> { new Author { au_id = "A" } };

        var result = repo.GetModelItemsAt(4);
        Assert.Null(result.Value);
        Assert.NotEqual(Passero.Framework.ExecutionResultCodes.Success, result.ResultCode);
    }

    [Fact]
    public void UndoChangesWithoutSnapshotReturnsFalse()
    {
        using var repo = new Repository<Author>();
        repo.ModelItem = new Author { au_id = "A" };
        repo.ModelItemShadow = null;
        Assert.False(repo.UndoChanges());
    }
}
