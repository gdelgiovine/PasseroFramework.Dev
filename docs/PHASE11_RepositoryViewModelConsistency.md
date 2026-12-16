# Phase 11 — Repository / ViewModel API consistency

**Repository:** `gdelgiovine/PasseroFramework.Dev` (private)  
**Baseline:** `master` @ `3673deb3cafb704d7b672a0a8e6f095a10637d11`  
**Working branch:** `audit/phase11-repository-viewmodel-consistency`  
**Date:** 6 November 2026  
**Author:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Scope

Review differences between Dapper `Repository<T>`, EF `EfRepository<T>` and
`ViewModel<T>`: exception/result propagation, original shadows, navigation and
Wisej binding, synchronous/asynchronous API behavior, idempotency and disposal.
Phase 9 (ADO.NET ownership) and Phase 10 (external EF contexts) are already
merged into master; do not reimplement them.

## Batch 1 — Failure handling and query diagnostics

### F11-01 — A failed ExecutionResult can lack an Exception

Both `ViewModel<T>.HandleExeception` (public legacy spelling preserved) and
`Repository<T>.HandleException` previously executed `throw result.Exception`
unconditionally in ThrowException mode. A failed result with a message but no
Exception could instead emit a misleading NullReferenceException. These handlers
now preserve the original exception if one exists; otherwise they throw
InvalidOperationException containing the original failure message (or the
operation context when the message is empty).

### F11-02 — Exception handler casts anonymous query parameters

`ViewModel<T>.GetItems`, `GetItemsAsync`, and `GetItemAsync` accept object
parameters. Their catch clauses previously cast the object to
`Dapper.DynamicParameters` while trying to construct DebugInfo. A valid
anonymous parameter bag could generate an InvalidCastException, hiding the
original error. The catch clauses now record only the parameter **type**, not
SQL expanded with parameter values. This keeps the catch path simple and avoids
printing parameter values in diagnostic output.

### F11-03 — Single-record read result bookkeeping

`ViewModel<T>.GetItem` and `GetItemAsync` now publish
`LastExecutionResult` after the underlying operation completes or throws.
The synchronous read now handles underlying exceptions like the asynchronous
read, preserving the original failure in `LastExecutionResult` before honoring
`ErrorNotificationMode`. The sync result's context label is corrected from
GetItems to GetItem.

## Tests added

`tests/Passero.Framework.Model.Tests/ViewModelErrorConsistencyTests.cs`
contains eight offline xUnit regression tests for: message-only failures,
original exception propagation, Dapper and ViewModel consistency, anonymous
parameter bags in sync/async read failures, and non-disclosure of parameter
values, including single-record sync/async reads. The tests use no database connection and no Wisej session.

**Verification status:** source-level review performed; tests have been
committed but **not yet executed** on a .NET runtime. A passing earlier master
CI run does **not** certify this branch. Run the targeted .NET 8 tests, then
the net48/net8/net9/net10 matrix on a Windows self-hosted runner before merge.

## Remaining Phase 11 audit

- Compare Dapper and EF single/batch write result codes and shadow updates,
  especially after warnings and caller-owned transactions; preserve their
  intentionally different ORM semantics.
- Characterize bindings and navigation cancellation with and without an active
  Wisej BindingSource, including event ordering and repeated calls.
- Review ViewModel re-initialization, repository replacement and disposal of
  owned vs caller-owned repository instances. Avoid changing public ownership
  contracts without explicit characterization.
- Check LastExecutionResult on all commands, including early returns and
  asynchronous errors; do not silently change existing exception policy.
- Verify a real Wisej.NET request/session when infrastructure is available.

## CI cost and governance

`model-characterization-tests.yml` runs exclusively on
`[self-hosted, Windows]`. The branch adds a narrow `pull_request` smoke
trigger for model changes targeting `master`: it executes only the `model-net8`
job (xUnit plus direct runtime assertions). The cross-target, NuGet and SQL
jobs remain restricted to the legacy characterization `push` or a manual
`workflow_dispatch/full` execution. Creating the Draft PR can trigger one
self-hosted smoke; no GitHub-hosted runners are configured. No changes to the
public `gdelgiovine/Passeroframework` repository, no merge into master.


## Batch 2 — Targeted navigation events and repository replacement

This is a **focused follow-up** to existing tests in `ViewModelStateSafetyTests`,
`ViewModelUndoSafetyTests` and the earlier Dapper/EF write regression suites.
It does not repeat persistence/shadow characterization.

### F11-05 — Navigation result and event ordering
`MoveToPosition` did not publish `LastExecutionResult` on successful,
cancelled, out-of-range or exception paths. It now publishes the returned
result in all paths. Offline regression tests cover the ordering of
`MoveRequest` and `MoveCompleted`, cancellation without a state change,
invalid indices, exceptions in event handlers, and `BindingSource` selection.
A real interactive Wisej.NET browser session is not asserted by these tests.

### F11-06 — Repository replacement and lifecycle
The old repository retained `Repository.ViewModel` after replacement,
and a bound `BindingSource` could still reference the old collection.
The replacement setter now:
- rejects an instance already attached to another live ViewModel;
- leaves the previous repository undisposed, but detaches its backlink;
- attaches the new repository through `IPasseroRepository<T>.ViewModel`;
- synchronizes cached navigation state, resets the snapshot key, and rebinds
  an existing `BindingSource` to the new collection;
- refuses assignment after `ViewModel.Dispose()`.

The existing public disposal behavior is otherwise **preserved**: disposal of
the ViewModel disposes the repository currently attached to it, even when
passed in externally; it does not close/dispose externally owned ADO.NET
connections. Replacement itself does not dispose the previous repository,
whose lifetime remains with the caller. A separate versioned API proposal is
required before changing this legacy ownership convention.

`ViewModel.Dispose()` now also detaches the backlink of its current repository
before invoking the existing repository disposal behavior. It remains
idempotent.

**Verification:** tests for this batch are added in
`ViewModelNavigationAndRepositoryReplacementTests.cs`; until its own CI run
completes, do not claim they have passed. This work does not modify Dapper/EF
write logic or transactional behavior.
