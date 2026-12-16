# Phase 14 — security concurrency and session isolation

**Date:** 2026-11-06  
**Author:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Scope and previous coverage

Do not redo the security implementation audit from Phase 8, existing
authorization checks, or identity-store lockout tests. This phase
targets multi-threaded ACL reads with concurrent policy updates and
isolated async enforcement of `SecurityAuthorization`.

## F14-01 — ACL is not thread-safe

`AccessControlList` previously used a mutable `List<T>` for `Add`,
`Remove`, `Count`, `Entries` and authorization traversal, without a
synchronization boundary. A concurrent update could invalidate the
enumerator in `IsAllowed`, and callers could observe a live
`AsReadOnly()` list changing during iteration.

Now `Add/Remove/Count` are synchronized and `Entries` returns a
stable, read-only snapshot captured under the same lock.
`IsAllowed` evaluates exactly one snapshot; the existing rule
semantics (deny precedence, requested permission bitmask) are unchanged.

This guarantees an **in-process** coherent ACL revision for each
authorization call. It does not implement distributed ACL
synchronization across multiple app server processes or live-policy
revocation of requests that have already begun.

## F14-02 — Concurrent async fail-closed scopes

`SecurityAuthorization.EnforceFailClosedForCurrentExecution()` was
already backed by `AsyncLocal<bool>`. Added a concurrent async
regression that holds a strict scope while an independent caller
executes with the non-strict legacy default, then verifies restoration.
This is new concurrency coverage, not a change to its existing API.

## Outstanding isolation boundaries

- `AuthenticatedSecuritySession.CurrentIdentityResolver` is a public
  static fallback delegate; a host must not set it to a callback
  capturing user-specific identity from one session.
- `SerialBarcodeReaderHub` has static process-global handlers and
  an exclusive-handler slot with no Wisej session boundary. A separate
  session-safe design is required before treating it as multi-user safe.
- True Wisej.NET 4.1 browser postback/session identity tests require a
  hosted integration environment; offline unit tests do not replace
  that certification.

## Test strategy

Three offline xUnit regressions:
1. immutable ACL snapshots after updates;
2. concurrent ACL writers and authorization readers;
3. isolated and restored `AsyncLocal` fail-closed policy.

One job on **Windows self-hosted** runs targeted net8 tests and
net48 core compilation; no GitHub-hosted minutes, SQL credentials or
database changes. Branch remains Draft and separate from Fases 12/13.


## CI results — validated 6 November 2026

**[Run #42201845585](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42201845585) SUCCESS**:
- `SecurityConcurrencySafetyTests`: **3/3 PASS** (net8 xUnit);
- `Passero.Framework` compilation: **PASS** on .NET Framework 4.8;
- one Windows self-hosted job; no SQL LIVE, no browser session.
- Tested source commit `67d7cb89d473c5f046362b343a64bdfa983fad4a`.
This documentation-only change does not modify the validated code.
