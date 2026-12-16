using System;
using System.Collections.Generic;
using Passero.Framework;
using PasseroDemo.Models;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Regression tests for UndoChanges: restore one item or all items without
/// discarding unrelated in-memory changes or corrupting selection/shadows.
/// No database connection is opened.
/// </summary>
public sealed class ViewModelUndoSafetyTests
{
    private static ViewModel<Author> CreateTwoAuthors()
    {
        var vm = new ViewModel<Author>();
        vm.ModelItems = new List<Author>
        {
            new Author { au_id = "A", au_fname = "original A" },
            new Author { au_id = "B", au_fname = "original B" }
        };
        vm.ModelItemsShadow = new List<Author>
        {
            new Author { au_id = "A", au_fname = "original A" },
            new Author { au_id = "B", au_fname = "original B" }
        };
        vm.CurrentModelItemIndex = 0;
        return vm;
    }

    [Fact]
    public void UndoCurrentRestoresOnlySelectedRecordAndKeepsOtherEdits()
    {
        var vm = CreateTwoAuthors();
        var list = vm.ModelItems;
        var other = vm.ModelItems[1];
        vm.ModelItems[0].au_fname = "edited A";
        other.au_fname = "edited B";

        var result = vm.UndoChanges(false);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Same(list, vm.ModelItems);
        Assert.Equal("original A", vm.ModelItems[0].au_fname);
        Assert.Same(other, vm.ModelItems[1]);
        Assert.Equal("edited B", vm.ModelItems[1].au_fname);
        Assert.Equal(0, vm.CurrentModelItemIndex);
        Assert.Same(vm.ModelItems[0], vm.ModelItem);
        Assert.Equal("original A", vm.ModelItemShadow.au_fname);
    }

    [Fact]
    public void UndoAllRestoresEverySnapshotAndKeepsSelection()
    {
        var vm = CreateTwoAuthors();
        vm.CurrentModelItemIndex = 1;
        vm.ModelItems[0].au_fname = "edited A";
        vm.ModelItems[1].au_fname = "edited B";

        var result = vm.UndoChanges(true);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal("original A", vm.ModelItems[0].au_fname);
        Assert.Equal("original B", vm.ModelItems[1].au_fname);
        Assert.Equal(1, vm.CurrentModelItemIndex);
        Assert.Same(vm.ModelItems[1], vm.ModelItem);
        Assert.NotSame(vm.ModelItem, vm.ModelItemShadow);
        vm.ModelItems[1].au_fname = "new edit";
        Assert.Equal("original B", vm.ModelItemShadow.au_fname);
        Assert.Equal("original B", vm.ModelItemsShadow[1].au_fname);
    }

    [Fact]
    public void CancelNewStandaloneItemNeverDeletesLastExistingRow()
    {
        var vm = CreateTwoAuthors();
        var other = vm.ModelItems[1];
        other.au_fname = "uncommitted B";
        var list = vm.ModelItems;
        var add = vm.AddNew(new Author { au_id = "C", au_fname = "pending" });
        Assert.True(add.Success, add.ResultMessage);
        Assert.True(vm.AddNewState);

        var result = vm.UndoChanges(false);

        Assert.True(result.Success, result.ResultMessage);
        Assert.False(vm.AddNewState);
        Assert.Same(list, vm.ModelItems);
        Assert.Equal(2, vm.ModelItems.Count);
        Assert.Same(other, vm.ModelItems[1]);
        Assert.Equal("uncommitted B", vm.ModelItems[1].au_fname);
        Assert.Equal(0, vm.CurrentModelItemIndex);
        Assert.Same(vm.ModelItems[0], vm.ModelItem);
    }

    [Fact]
    public void UndoWithoutSelectionDoesNotOverwriteOtherRows()
    {
        var vm = CreateTwoAuthors();
        vm.CurrentModelItemIndex = -1;
        var other = vm.ModelItems[1];
        other.au_fname = "not yet saved";
        vm.ModelItemShadow = new Author { au_id = "S", au_fname = "snapshot" };
        vm.ModelItem = new Author { au_id = "S", au_fname = "modified" };

        var result = vm.UndoChanges(false);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal("snapshot", vm.ModelItem.au_fname);
        Assert.Same(other, vm.ModelItems[1]);
        Assert.Equal("not yet saved", vm.ModelItems[1].au_fname);
        Assert.Equal(-1, vm.CurrentModelItemIndex);
    }

    [Fact]
    public void UndoBoundItemMaintainsSelectionAndOtherEditedRows()
    {
        var vm = CreateTwoAuthors();
        using var source = new BindingSource { DataSource = vm.ModelItems };
        vm.SetBindingSource(source);
        vm.CurrentModelItemIndex = 1;
        source.Position = 1;
        vm.ModelItems[0].au_fname = "edited A";
        vm.ModelItems[1].au_fname = "edited B";

        var result = vm.UndoChanges(false);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal("edited A", vm.ModelItems[0].au_fname);
        Assert.Equal("original B", vm.ModelItems[1].au_fname);
        Assert.Equal(1, vm.CurrentModelItemIndex);
        Assert.Equal(1, source.Position);
        Assert.Same(vm.ModelItems[1], source.Current);
    }

    [Fact]
    public void UndoCancellationPreservesAllPendingChanges()
    {
        var vm = CreateTwoAuthors();
        vm.ModelItems[0].au_fname = "edited";
        vm.UndoRequest += (ref bool cancel) => cancel = true;

        var result = vm.UndoChanges(true);

        Assert.False(result.Success);
        Assert.Equal("edited", vm.ModelItems[0].au_fname);
        Assert.Equal(0, vm.CurrentModelItemIndex);
    }

    [Fact]
    public void UndoCurrentWithoutSnapshotFailsWithoutDiscardingEdits()
    {
        var vm = CreateTwoAuthors();
        vm.ModelItemsShadow = new List<Author>();
        vm.ModelItemShadow = null;
        vm.ModelItems[0].au_fname = "edited";
        var second = vm.ModelItems[1];

        var result = vm.UndoChanges(false);

        Assert.False(result.Success);
        Assert.Equal("edited", vm.ModelItems[0].au_fname);
        Assert.Same(second, vm.ModelItems[1]);
        Assert.Equal(0, vm.CurrentModelItemIndex);
    }
}
