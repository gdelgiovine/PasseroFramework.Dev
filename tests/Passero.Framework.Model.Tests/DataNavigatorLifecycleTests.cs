using System;
using System.Collections.Generic;
using Passero.Framework;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>Phase 13: DataNavigator lifecycle under Wisej.NET 4.1 (offline).</summary>
public sealed class DataNavigatorLifecycleTests
{
    private static ViewModel<Author> MakeVm(string name, string id)
    {
        var vm = new ViewModel<Author>(Name: name);
        vm.ModelItems = new List<Author> { new Author { au_id = id } };
        vm.ModelItemsShadow = new List<Author> { new Author { au_id = id } };
        vm.CurrentModelItemIndex = 0;
        return vm;
    }

    [Fact]
    public void SwitchDetachesOldViewModelAndRebindsNewGrid()
    {
        using var nav = new DataNavigator();
        var first = MakeVm("First", "A");
        var second = MakeVm("Second", "B");
        using var oldGrid = new DataGridView();
        using var newGrid = new DataGridView();

        Assert.True(nav.AddViewModel(first, DataGridView: oldGrid).Success);
        Assert.True(nav.AddViewModel(second, DataGridView: newGrid).Success);
        nav.SetActiveViewModel(first);
        Assert.Same(nav, (object)first.DataNavigator);
        Assert.Same(first.ModelItems, oldGrid.DataSource);

        nav.SetActiveViewModel(second);
        Assert.Null((object)first.DataNavigator);
        Assert.Same(nav, (object)second.DataNavigator);
        Assert.Same(second.ModelItems, newGrid.DataSource);
        Assert.Equal("A", first.ModelItems[0].au_id);
        Assert.Equal("B", second.ModelItems[0].au_id);
    }

    [Fact]
    public void RepeatedActivationPreservesSingleActiveViewModel()
    {
        using var nav = new DataNavigator();
        var vm = MakeVm("Current", "A");
        using var grid = new DataGridView();
        Assert.True(nav.AddViewModel(vm, DataGridView: grid).Success);

        nav.SetActiveViewModel(vm);
        nav.SetActiveViewModel(vm);
        nav.SetActiveViewModel(vm);

        Assert.Same(nav, (object)vm.DataNavigator);
        Assert.Same(vm.ModelItems, grid.DataSource);
    }

    [Fact]
    public void DisposeDetachesBacklinkButDoesNotDisposeBorrowedViewModel()
    {
        var nav = new DataNavigator();
        var vm = MakeVm("Current", "A");
        using var grid = new DataGridView();
        Assert.True(nav.AddViewModel(vm, DataGridView: grid).Success);
        nav.SetActiveViewModel(vm);

        nav.Dispose();

        Assert.Null((object)vm.DataNavigator);
        Assert.Equal("A", vm.ModelItem.au_id);
        Assert.Single(vm.ModelItems);
    }
}
