using Passero.Framework;
using PasseroDemo.Models;
using Xunit;
using Wisej.Web;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Regressioni offline per l'integrità del modello selezionato e degli shadow
/// in ViewModel. Non viene aperta alcuna connessione SQL.
/// </summary>
public sealed class ViewModelStateSafetyTests
{
    [Fact]
    public void NavigationKeepsTheOriginalKeySnapshot()
    {
        var vm = new ViewModel<Author>();
        var first = new Author { au_id = "A", au_fname = "first" };
        var second = new Author { au_id = "B", au_fname = "second" };
        vm.ModelItems = new List<Author> { first, second };
        vm.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A", au_fname = "original first" },
            new Author { au_id = "B", au_fname = "original second" }
        };
        vm.CurrentModelItemIndex = 0;

        // Editing a primary key must not silently change the WHERE original key.
        second.au_id = "B2";
        second.au_fname = "edited";
        var moved = vm.MoveAtItem(1);

        Assert.True(moved.Success);
        Assert.Same(second, vm.ModelItem);
        Assert.Equal("B", vm.ModelItemShadow.au_id);
        Assert.Equal("original second", vm.ModelItemShadow.au_fname);
        Assert.NotSame(vm.ModelItem, vm.ModelItemShadow);
    }

    [Fact]
    public void ResetCollectionClearsSelectionAndAllShadows()
    {
        var vm = new ViewModel<Author>();
        vm.ModelItems = new List<Author> { new Author { au_id = "A" } };
        vm.ModelItemsShadow = new List<Author> { new Author { au_id = "A" } };
        vm.CurrentModelItemIndex = 0;

        vm.ResetModelItems();

        Assert.Empty(vm.ModelItems);
        Assert.Empty(vm.ModelItemsShadow);
        Assert.Equal(-1, vm.CurrentModelItemIndex);
        Assert.Null(vm.ModelItem);
        Assert.Null(vm.ModelItemShadow);
    }

    [Fact]
    public void AddNewDoesNotAliasTheCurrentShadow()
    {
        var vm = new ViewModel<Author>();
        var item = new Author { au_id = "NEW", au_fname = "original" };

        var result = vm.AddNew(item);

        Assert.True(result.Success);
        Assert.True(vm.AddNewState);
        Assert.NotSame(vm.ModelItem, vm.ModelItemShadow);
        item.au_fname = "edited";
        Assert.Equal("original", vm.ModelItemShadow.au_fname);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindingSourceAddNewPreservesPendingItemAndUndoRestoresSelection(bool explicitItem)
    {
        var vm = new ViewModel<Author>();
        var first = new Author { au_id = "A", au_fname = "first" };
        var second = new Author { au_id = "B", au_fname = "second" };
        vm.ModelItems = new List<Author> { first, second };
        vm.SetModelItemsShadow();
        using var source = new BindingSource { DataSource = vm.ModelItems };
        vm.SetBindingSource(source);
        source.Position = 1;
        vm.CurrentModelItemIndex = 1;
        var pending = new Author { au_fname = "default name" };

        var result = explicitItem ? vm.AddNew(pending) : vm.AddNew();

        Assert.True(result.Success, result.ResultMessage);
        Assert.True(vm.AddNewState);
        Assert.Equal(3, vm.ModelItems.Count);
        Assert.Equal(2, vm.CurrentModelItemIndex);
        Assert.Equal(1, vm.AddNewCurrentModelItemIndex);
        Assert.Same(vm.ModelItem, source.Current);
        Assert.Same(vm.ModelItem, vm.ModelItems[2]);
        Assert.NotSame(second, vm.ModelItem);
        Assert.NotSame(vm.ModelItem, vm.ModelItemShadow);
        Assert.Equal(explicitItem ? pending.au_fname : new Author().au_fname, vm.ModelItem.au_fname);
        Assert.Equal(vm.ModelItem.au_fname, vm.ModelItemShadow.au_fname);
        if (explicitItem) Assert.Same(pending, vm.ModelItem);
        Assert.Same(first, vm.ModelItems[0]);
        Assert.Same(second, vm.ModelItems[1]);

        var undo = vm.UndoChanges();
        Assert.True(undo.Success, undo.ResultMessage);
        Assert.False(vm.AddNewState);
        Assert.Equal(2, vm.ModelItems.Count);
        Assert.Same(first, vm.ModelItems[0]);
        Assert.Same(second, vm.ModelItems[1]);
        Assert.Equal(1, vm.CurrentModelItemIndex);
        Assert.Same(second, vm.ModelItem);
        Assert.Same(second, source.Current);
        Assert.Equal("second", second.au_fname);
    }

    [Fact]
    public void FailedBoundDeleteDoesNotRemoveItemBeforePersistence()
    {
        var vm = new ViewModel<Author>();
        var item = new Author { au_id = "A" };
        vm.ModelItems = new List<Author> { item };
        vm.ModelItemsShadow = new List<Author> { new Author { au_id = "A" } };
        vm.CurrentModelItemIndex = 0;
        using var source = new BindingSource { DataSource = vm.ModelItems };
        vm.SetBindingSource(source);

        // There is intentionally no database connection, so no DELETE can
        // succeed. The bound collection must remain unchanged in all cases.
        try { vm.DeleteItem(item); }
        catch (Exception) { /* ErrorNotificationMode may throw on failed DML. */ }

        Assert.Single(vm.ModelItems);
        Assert.Same(item, vm.ModelItems[0]);
        Assert.Equal("A", vm.ModelItem.au_id);
    }

    [Fact]
    public void UndoWithNoSelectedIndexDoesNotAccessNegativeListPosition()
    {
        var vm = new ViewModel<Author>();
        vm.ModelItems = new List<Author> { new Author { au_id = "A" } };
        vm.ModelItemsShadow = new List<Author> { new Author { au_id = "A" } };
        vm.ModelItemShadow = new Author { au_id = "A" };

        var result = vm.UndoChanges();

        Assert.True(result.Success);
        Assert.Single(vm.ModelItems);
    }
    [Fact]
    public void ManualBindingReadsAndWritesTheRegisteredProperty()
    {
        var vm = new ViewModel<Author> { DataBindingMode = DataBindingMode.Passero };
        var author = new Author { au_id = "A", au_fname = "old" };
        vm.ModelItem = author;

        using var input = new TextBox { Name = "firstName", Text = "new" };
        vm.AddControl(input, "Text", nameof(Author.au_fname), BindingBehaviour.SelectUpdate);

        Assert.Equal(1, vm.ReadControls());
        Assert.Equal("new", author.au_fname);

        author.au_fname = "from model";
        Assert.Equal(1, vm.WriteControls());
        Assert.Equal("from model", input.Text);
        Assert.Equal(1, vm.ClearControls());
        Assert.Equal(string.Empty, input.Text);
    }

    [Fact]
    public void ReadControlDoesNotReadBindingsWithSimilarPropertyNames()
    {
        var vm = new ViewModel<Author> { DataBindingMode = DataBindingMode.Passero };
        using var input = new TextBox { Name = "prefixTest", Text = "changed" };
        vm.AddControl(input, "Text", nameof(Author.au_fname), BindingBehaviour.Update);
        vm.AddControl(input, "TextAlign", nameof(Author.au_lname), BindingBehaviour.Update);

        var author = new Author { au_id = "A", au_fname = "before", au_lname = "unchanged" };
        Assert.Equal(1, vm.ReadControl(author, input, "Text"));
        Assert.Equal("changed", author.au_fname);
        Assert.Equal("unchanged", author.au_lname);
    }

    [Fact]
    public void ReadControlRespectsInsertOnlyAndInheritedBehaviours()
    {
        var vm = new ViewModel<Author> { DataBindingMode = DataBindingMode.Passero };
        using var input = new TextBox { Name = "insertOnly", Text = "new value" };
        vm.AddControl(input, "Text", nameof(Author.au_fname), BindingBehaviour.Insert);

        var author = new Author { au_id = "A", au_fname = "unchanged" };
        vm.AddNewState = false;
        Assert.Equal(0, vm.ReadControl(author, input));
        Assert.Equal("unchanged", author.au_fname);

        vm.AddNewState = true;
        Assert.Equal(1, vm.ReadControl(author, input));
        Assert.Equal("new value", author.au_fname);

        vm.bindingBehaviour = BindingBehaviour.SelectUpdate;
        vm.AddControl(input, "Text", nameof(Author.au_fname), BindingBehaviour.InheritFromViewModel);
        vm.AddNewState = true;
        Assert.Equal(0, vm.ReadControl(author, input));

        vm.AddNewState = false;
        input.Text = "updated";
        Assert.Equal(1, vm.ReadControl(author, input));
        Assert.Equal("updated", author.au_fname);
    }

    [Fact]
    public void SetModelItemsShadowCopiesActualRepositoryCollection()
    {
        var vm = new ViewModel<Author>();
        var item = new Author { au_id = "A", au_fname = "initial" };
        vm.ModelItems = new List<Author> { item };

        var snapshot = vm.SetModelItemsShadow();

        Assert.Single(snapshot);
        Assert.NotSame(item, snapshot[0]);
        item.au_fname = "modified";
        Assert.Equal("initial", snapshot[0].au_fname);
        Assert.Same(vm.Repository.ModelItemsShadow, snapshot);
    }

    [Fact]
    public void RemoveControlInBindingSourceModeDoesNotAccessRemovedEntry()
    {
        var vm = new ViewModel<Author>();
        using var input = new TextBox { Name = "toRemove" };
        vm.SetBindingSource(new BindingSource());
        vm.AddControl(input, "Text", nameof(Author.au_fname));

        Assert.Equal(1, vm.RemoveControl(input, "Text"));
        Assert.Equal(0, vm.RemoveControl(input, "Text"));
    }

    [Fact]
    public void DuplicateControlNamesCannotSilentlyRedirectBinding()
    {
        var vm = new ViewModel<Author>();
        using var first = new TextBox { Name = "sameName" };
        using var second = new TextBox { Name = "sameName" };

        Assert.True(vm.AddControl(first, "Text", nameof(Author.au_fname)));
        Assert.Throws<InvalidOperationException>(() =>
            vm.AddControl(second, "Text", nameof(Author.au_lname)));
        Assert.Same(first, vm.DataBindControls["samename|text"].Control);
    }

}
