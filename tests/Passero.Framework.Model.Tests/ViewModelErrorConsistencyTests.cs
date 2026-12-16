using System;
using System.Threading.Tasks;
using Passero.Framework;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Phase 11: error reporting must preserve the original failure and never
/// introduce a diagnostic cast exception. No database or Wisej session needed.
/// </summary>
public sealed class ViewModelErrorConsistencyTests
{
    [Fact]
    public void ViewModelFailedResultWithoutExceptionReportsItsMessage()
    {
        using var vm = new ViewModel<Author>();
        var failure = new ExecutionResult("ViewModel.Save")
        {
            ResultCode = ExecutionResultCodes.Failed,
            ResultMessage = "Record not found."
        };

        var thrown = Assert.Throws<InvalidOperationException>(() => vm.HandleExeception(failure));

        Assert.Equal("Record not found.", thrown.Message);
    }

    [Fact]
    public void ViewModelFailedResultPreservesTheOriginalException()
    {
        using var vm = new ViewModel<Author>();
        var original = new ArgumentException("Invalid operation.");
        var failure = new ExecutionResult("ViewModel.Update")
        {
            ResultCode = ExecutionResultCodes.Failed,
            Exception = original
        };

        Assert.Same(original, Assert.Throws<ArgumentException>(() => vm.HandleExeception(failure)));
    }

    [Fact]
    public void RepositoryFailedResultWithoutExceptionReportsItsMessage()
    {
        using var repository = new Repository<Author>();
        var failure = new ExecutionResult("Repository.Update")
        {
            ResultCode = ExecutionResultCodes.Failed,
            ResultMessage = "No row updated."
        };

        var thrown = Assert.Throws<InvalidOperationException>(() => repository.HandleException(failure));

        Assert.Equal("No row updated.", thrown.Message);
    }

    [Fact]
    public void RepositoryFailedResultPreservesTheOriginalException()
    {
        using var repository = new Repository<Author>();
        var original = new ArgumentException("Invalid operation.");
        var failure = new ExecutionResult("Repository.Update")
        {
            ResultCode = ExecutionResultCodes.Failed,
            Exception = original
        };

        Assert.Same(original, Assert.Throws<ArgumentException>(() => repository.HandleException(failure)));
    }

    [Fact]
    public void GetItemsDoesNotReplaceTheDatabaseFailureWithAnInvalidParameterCast()
    {
        using var vm = new ViewModel<Author>();
        // No connection: the underlying query must fail. Anonymous parameters
        // are a supported API input and must not be cast to DynamicParameters.
        var thrown = Assert.ThrowsAny<Exception>(() =>
            vm.GetItems("SELECT * FROM authors WHERE au_id = @id", new { id = "SECRET_PARAMETER" }));

        Assert.IsNotType<InvalidCastException>(thrown);
        Assert.False(vm.LastExecutionResult.Success);
        Assert.NotNull(vm.LastExecutionResult.Exception);
        Assert.IsNotType<InvalidCastException>(vm.LastExecutionResult.Exception);
        Assert.DoesNotContain("SECRET_PARAMETER", vm.LastExecutionResult.DebugInfo ?? string.Empty);
    }

    [Fact]
    public async Task GetItemsAsyncDoesNotReplaceTheDatabaseFailureWithAnInvalidParameterCast()
    {
        using var vm = new ViewModel<Author>();
        var thrown = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await vm.GetItemsAsync("SELECT * FROM authors WHERE au_id = @id", new { id = "SECRET_PARAMETER" });
        });

        Assert.IsNotType<InvalidCastException>(thrown);
        Assert.False(vm.LastExecutionResult.Success);
        Assert.NotNull(vm.LastExecutionResult.Exception);
        Assert.IsNotType<InvalidCastException>(vm.LastExecutionResult.Exception);
        Assert.DoesNotContain("SECRET_PARAMETER", vm.LastExecutionResult.DebugInfo ?? string.Empty);
    }

    [Fact]
    public void GetItemRecordsTheOriginalFailureWithAnonymousParameters()
    {
        using var vm = new ViewModel<Author>();
        var thrown = Assert.ThrowsAny<Exception>(() =>
            vm.GetItem("SELECT * FROM authors WHERE au_id = @id", new { id = "SECRET_PARAMETER" }));

        Assert.IsNotType<InvalidCastException>(thrown);
        Assert.False(vm.LastExecutionResult.Success);
        Assert.NotNull(vm.LastExecutionResult.Exception);
        Assert.IsNotType<InvalidCastException>(vm.LastExecutionResult.Exception);
        Assert.DoesNotContain("SECRET_PARAMETER", vm.LastExecutionResult.DebugInfo ?? string.Empty);
    }

    [Fact]
    public async Task GetItemAsyncRecordsTheOriginalFailureWithAnonymousParameters()
    {
        using var vm = new ViewModel<Author>();
        var thrown = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await vm.GetItemAsync("SELECT * FROM authors WHERE au_id = @id", new { id = "SECRET_PARAMETER" });
        });

        Assert.IsNotType<InvalidCastException>(thrown);
        Assert.False(vm.LastExecutionResult.Success);
        Assert.NotNull(vm.LastExecutionResult.Exception);
        Assert.IsNotType<InvalidCastException>(vm.LastExecutionResult.Exception);
        Assert.DoesNotContain("SECRET_PARAMETER", vm.LastExecutionResult.DebugInfo ?? string.Empty);
    }
}
