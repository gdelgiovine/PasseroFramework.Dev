using System.Reflection;
using Dapper;
using Passero.Framework;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Verifiche senza connessione: identità per chiave e associazione al corretto
/// shadow originale. I test non effettuano operazioni sul database.
/// </summary>
public sealed class RepositoryPersistenceStateTests
{
    private static T InvokePrivate<T>(object target, string method, params object[] args)
    {
        var mi = target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Private method missing: " + method);
        return (T)mi.Invoke(target, args)!;
    }

    [Fact]
    public void DeleteUsesPrimaryKeyEvenIfNonKeyPropertiesDiffer()
    {
        using var repo = new Repository<Author>();
        var first = new Author { au_id = "A", au_fname = "Changed locally" };
        var second = new Author { au_id = "B", au_fname = "Second" };
        repo.ModelItems = new List<Author> { first, second };
        repo.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A", au_fname = "Original" },
            new Author { au_id = "B", au_fname = "Original B" }
        };
        repo.CurrentModelItemIndex = 1;

        // The item supplied for deletion is a detached instance: matching
        // mutable fields is not a valid way to identify its row.
        bool removed = InvokePrivate<bool>(repo, "SyncAfterDelete",
            new Author { au_id = "A", au_fname = "Some other value" });

        Assert.True(removed);
        Assert.Equal(new[] { "B" }, repo.ModelItems!.Select(a => a.au_id));
        Assert.Equal(new[] { "B" }, repo.ModelItemsShadow!.Select(a => a.au_id));
        Assert.Equal("B", repo.ModelItem!.au_id);
        Assert.Equal("B", repo.ModelItemShadow!.au_id);
        Assert.Equal(0, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void DeleteSelectedItemMovesToValidRemainingRecord()
    {
        using var repo = new Repository<Author>();
        repo.ModelItems = new List<Author>
        {
            new Author { au_id = "A" }, new Author { au_id = "B" }
        };
        repo.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A" }, new Author { au_id = "B" }
        };
        repo.CurrentModelItemIndex = 1;

        Assert.True(InvokePrivate<bool>(repo, "SyncAfterDelete", new Author { au_id = "B" }));
        Assert.Equal("A", repo.ModelItem!.au_id);
        Assert.Equal("A", repo.ModelItemShadow!.au_id);
        Assert.Equal(0, repo.CurrentModelItemIndex);
    }

    [Fact]
    public void CompositeDeleteMatchesAllKeyComponents()
    {
        using var repo = new Repository<PrimaryKeyConsistencyTests.CompositeMapped>();
        var first = new PrimaryKeyConsistencyTests.CompositeMapped { First = "A", Second = "X" };
        var second = new PrimaryKeyConsistencyTests.CompositeMapped { First = "A", Second = "Y" };
        repo.ModelItems = new List<PrimaryKeyConsistencyTests.CompositeMapped> { first, second };
        repo.ModelItemsShadow = new List<PrimaryKeyConsistencyTests.CompositeMapped>
        {
            new() { First = "A", Second = "X" },
            new() { First = "A", Second = "Y" }
        };
        repo.CurrentModelItemIndex = 0;

        Assert.True(InvokePrivate<bool>(repo, "SyncAfterDelete",
            new PrimaryKeyConsistencyTests.CompositeMapped { First = "A", Second = "Y" }));
        Assert.Equal("X", Assert.Single(repo.ModelItems!).Second);
        Assert.Equal("X", Assert.Single(repo.ModelItemsShadow!).Second);
        Assert.Equal("X", repo.ModelItem!.Second);
    }

    [Fact]
    public void UpdateDetachedItemNeverUsesCurrentSelectionPrimaryKey()
    {
        using var repo = new Repository<Author>();
        var selected = new Author { au_id = "A", au_fname = "Selected" };
        var other = new Author { au_id = "B", au_fname = "Detached" };
        repo.ModelItems = new List<Author> { selected };
        repo.ModelItemsShadow = new List<Author> { new Author { au_id = "A" } };
        repo.CurrentModelItemIndex = 0;

        var parameters = InvokePrivate<DynamicParameters>(repo,
            "CreateUpdateParameters", other, null!);

        Assert.Equal("B", parameters.Get<string>("au_id_shadow"));
    }

    [Fact]
    public void UpdateCollectionItemUsesItsOwnOriginalKeySnapshot()
    {
        using var repo = new Repository<Author>();
        var first = new Author { au_id = "A" };
        var second = new Author { au_id = "B2" };
        repo.ModelItems = new List<Author> { first, second };
        repo.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A" },
            new Author { au_id = "B" }
        };
        repo.CurrentModelItemIndex = 0;

        var parameters = InvokePrivate<DynamicParameters>(repo,
            "CreateUpdateParameters", second, null!);
        Assert.Equal("B", parameters.Get<string>("au_id_shadow"));
        Assert.Equal("B2", parameters.Get<string>("au_id"));
    }
}
