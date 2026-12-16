# Phase 16 — reflection execution and side-effect safety

**Date:** 2026-11-06  
**Author:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Confirmed defect: fallback could run an operation twice

`ReflectionHelper.CallByNameOptimized` catches all exceptions from
`MethodInfo.Invoke`, `PropertyInfo.GetValue` and `SetValue`, including
`TargetInvocationException`. The generic catch then calls
`Microsoft.VisualBasic.Interaction.CallByName` as a fallback.

If the invoked method or property body writes state and then throws,
`TargetInvocationException` means the invocation **already occurred**:
the fallback may execute the method/getter/setter a second time,
duplicating a transaction, I/O operation or other side effect.

The patch handles `TargetInvocationException` **before** the fallback
by rethrowing its original `InnerException` with preserved stack
(`ExceptionDispatchInfo`). The legacy VB binder remains as a fallback
for resolution/binding errors before user code has executed.
No public API signature changes.

## Focused characterization

Four targeted xUnit tests:
1. failed method increments its counter exactly once;
2. failing property getter reads exactly once;
3. failing setter mutates once;
4. successful method invocation still returns the expected value.

Windows self-hosted only: one net8 focused test job and net48 core
compilation. No persistence or SQL tests are repeated.

## Other identified performance risks (not silently modified)

- The reflection caches are indexed by `Type.FullName` plus member
  name rather than a `Type` identity. Two dynamically loaded types
  with the same full name from different assemblies can share a
  cache entry. Requires separate workload/AssemblyLoadContext tests.
- Overload selection first matches parameter counts, not argument
  types, before falling back to the VB binder. Requires an explicit
  binding-semantics characterization before changing behavior.
- A hosted Wisej.NET 4.1 lifecycle and multi-session workload remains
  outside the offline test suite.

PR Draft, no merge, no hosted runners or schema modifications.
