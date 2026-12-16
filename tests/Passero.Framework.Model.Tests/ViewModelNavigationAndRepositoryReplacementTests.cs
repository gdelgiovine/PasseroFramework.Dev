using System;
using System.Collections.Generic;
using Passero.Framework;
using PasseroDemo.Models;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Phase 11: narrow offline checks for ViewModel navigation events, selection
/// and direct Repository replacement. No DB or interactive Wisej session.
/// </summary>
public sealed class ViewModelNavigationAndRepositoryReplacementTests
{
    private static Repository<Author> MakeRepository(params string[] ids)
    {
        var repo = new Repository<Author>();
        repo.ModelItems = new List<Author>();
        repo.ModelItemsShadow = new List<Author>();
        foreach (var id in ids)
        {
            repo.ModelItems.Add(new Author { au_id = id, au_fname = id + " current" });
            repo.ModelItemsShadow.Add(new Author { au_id = id, au_fname = id + " original" });
        }
        if (ids.Length > 0)
            repo.CurrentModelItemIndex = 0;
        return repo;
    }

    [Fact]
    public void RepositoryReplacementDetachesOldAndAttachesNewWithoutDisposingOld()
    {
        var oldRepo = MakeRepository("A");
        var newRepo = MakeRepository("B");
        using var vm = new ViewModel<Author>(oldRepo);
        Assert.Same(vm, oldRepo.ViewModel);

        vm.Repository = newRepo;

        Assert.Null(oldRepo.ViewModel);
        Assert.Same(vm, newRepo.ViewModel);
        Assert.Same(newRepo, vm.Repository);
        Assert.Single(oldRepo.ModelItems);
        Assert.Equal("B", vm.ModelItem.au_id);
        Assert.Equal(0, vm.CurrentModelItemIndex);
    }

    [Fact]
    public void ReplacementRebindsExistingWisejBindingSourceToNewCollection()
    {
        var oldRepo = MakeRepository("A");
        var newRepo = MakeRepository("B", "C");
        newRepo.CurrentModelItemIndex = 1;
        using var vm = new ViewModel<Author>(oldRepo);
        using var bindingSource = new BindingSource { DataSource = vm.ModelItems };
        vm.SetBindingSource(bindingSource);

        vm.Repository = newRepo;

        Assert.Same(newRepo.ModelItems, bindingSource.DataSource);
        Assert.Equal(1, bindingSource.Position);
        Assert.Equal(1, vm.CurrentModelItemIndex);
        Assert.Same(newRepo.ModelItems[1], bindingSource.Current);
    }

    [Fact]
    public void ReassigningSameRepositoryIsIdempotent()
    {
        var repo = MakeRepository("A");
        using var vm = new ViewModel<Author>(repo);

        vm.Repository = repo;
        vm.Repository = repo;

        Assert.Same(repo, vm.Repository);
        Assert.Same(vm, repo.ViewModel);
        Assert.Single(repo.ModelItems);
    }

    [Fact]
    public void RepositoryAlreadyAttachedToAnotherViewModelCannotBeStolen()
    {
        var firstRepo = MakeRepository("A");
        var secondRepo = MakeRepository("B");
        using var firstVm = new ViewModel<Author>(firstRepo);
        using var secondVm = new ViewModel<Author>(secondRepo);

        Assert.Throws<InvalidOperationException>(() => secondVm.Repository = firstRepo);

        Assert.Same(firstRepo, firstVm.Repository);
        Assert.Same(firstVm, firstRepo.ViewModel);
        Assert.Same(secondRepo, secondVm.Repository);
        Assert.Same(secondVm, secondRepo.ViewModel);
    }

    [Fact]
    public void DisposeDetachesCurrentRepositoryAndDoesNotDisposeReplacedRepository()
    {
        var oldRepo = MakeRepository("A");
        var newRepo = MakeRepository("B");
        var vm = new ViewModel<Author>(oldRepo);
        vm.Repository = newRepo;

        vm.Dispose();
        vm.Dispose();

        Assert.Null(oldRepo.ViewModel);
        Assert.Single(oldRepo.ModelItems);
        Assert.Null(newRepo.ViewModel);
        Assert.Empty(newRepo.ModelItems); // Current, owned-by-ViewModel legacy contract
        Assert.Throws<ObjectDisposedException>(() => vm.Repository = MakeRepository("C"));
    }

    [Fact]
    public void SuccessfulNavigationRaisesRequestBeforeCompletionAndPreservesShadow()
    {
        using var vm = new ViewModel<Author>(MakeRepository("A", "B"));
        var order = new List<string>();
        vm.MoveRequest += (NavigationOperation op, ref bool cancel) =>
        {
            order.Add("request:" + op);
            Assert.Equal(0, vm.CurrentModelItemIndex);
        };
        vm.MoveCompleted += op =>
        {
            order.Add("completed:" + op);
            Assert.Equal(1, vm.CurrentModelItemIndex);
        };
        vm.ModelItems[1].au_id = "B_CHANGED";

        var result = vm.MoveAtItem(1);

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(new[] { "request:MoveAt", "completed:MoveAt" }, order);
        Assert.Equal("B", vm.ModelItemShadow.au_id);
        Assert.Equal("B_CHANGED", vm.ModelItem.au_id);
        Assert.True(vm.LastExecutionResult.Success);
    }

    [Fact]
    public void CancelledNavigationLeavesSelectionUnchangedAndRecordsFailure()
    {
        using var vm = new ViewModel<Author>(MakeRepository("A", "B"));
        int completed = 0;
        vm.MoveRequest += (NavigationOperation op, ref bool cancel) => cancel = true;
        vm.MoveCompleted += op => completed++;

        var result = vm.MoveNextItem();

        Assert.False(result.Success);
        Assert.Equal(0, completed);
        Assert.Equal(0, vm.CurrentModelItemIndex);
        Assert.Equal("A", vm.ModelItem.au_id);
        Assert.Equal("A", vm.ModelItemShadow.au_id);
        Assert.False(vm.LastExecutionResult.Success);
        Assert.Contains("cancelled", vm.LastExecutionResult.ResultMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidNavigationReportsFailureWithoutCompletedEvent()
    {
        using var vm = new ViewModel<Author>(MakeRepository("A", "B"));
        int completed = 0;
        vm.MoveCompleted += op => completed++;

        var result = vm.MoveAtItem(99);

        Assert.False(result.Success);
        Assert.Equal(0, completed);
        Assert.Equal(0, vm.CurrentModelItemIndex);
        Assert.False(vm.LastExecutionResult.Success);
    }

    [Fact]
    public void EventHandlerExceptionIsReportedWithoutChangingSelection()
    {
        using var vm = new ViewModel<Author>(MakeRepository("A", "B"));
        int completed = 0;
        vm.MoveRequest += (NavigationOperation op, ref bool cancel) =>
            throw new InvalidOperationException("navigation handler failure");
        vm.MoveCompleted += op => completed++;

        var result = vm.MoveNextItem();

        Assert.False(result.Success);
        Assert.Equal(0, completed);
        Assert.Equal(0, vm.CurrentModelItemIndex);
        Assert.IsType<InvalidOperationException>(vm.LastExecutionResult.Exception);
        Assert.Equal("navigation handler failure", vm.LastExecutionResult.ResultMessage);
    }

    [Fact]
    public void BoundNavigationMaintainsBindingSourceAndRepositorySelection()
    {
        using var vm = new ViewModel<Author>(MakeRepository("A", "B"));
        using var source = new BindingSource { DataSource = vm.ModelItems };
        vm.SetBindingSource(source);
        int completionCount = 0;
        vm.MoveCompleted += op => completionCount++;

        var result = vm.MoveNextItem();

        Assert.True(result.Success, result.ResultMessage);
        Assert.Equal(1, vm.CurrentModelItemIndex);
        Assert.Equal(1, source.Position);
        Assert.Same(vm.ModelItem, source.Current);
        Assert.Equal(1, completionCount);
        Assert.True(vm.LastExecutionResult.Success);
    }
}
