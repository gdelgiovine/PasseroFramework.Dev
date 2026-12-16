# Phase 15 — public API compatibility across supported runtimes

**Date:** 2026-11-06  
**Author:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Matrix and design contract

- Supported runtimes: .NET Framework 4.8, .NET 8, 9, 10.
- UI platform: Wisej.NET 4.1.x exclusively. No Wisej 3.5 target.
- **Expected differences:** EF6 public types/constructors only on net48,
  EF Core-related types/constructors on modern TFMs.
- **Expected common API:** main `ViewModel<T>`, `Repository<T>`,
  `ExecutionResult` and cross-target non-ORM-facing members.

## Source of truth

The existing `Model.RuntimeProbe` checks behavior such as notifications,
metadata and cloning on supported TFMs. It does not inventory the compiled
public method/constructor/property-accessor surface. This new
`Compare-ApiSurface.ps1` uses the `System.Reflection.Metadata` API and
`PEReader`, not `Assembly.Load`, so different CLR/EF dependencies
do not interfere with the comparison.

The tool collects exported `Passero.Framework*` type names and public
method names + parameter counts (including property accessors) per target.
The signatures are a **coarse compatibility inventory**, not proof of
binary identity or semantic equivalence; overload parameter types,
generic constraints and return types are not compared.

The CI job verifies that required core types remain exposed on all TFMs,
prints bounded differences relative to net8, and does not fail on
intentional target-specific EF API differences. The audited differences
must be classified before claiming full API parity.

## CI and governance

One job on Windows self-hosted builds the core assembly four times with
NuGet packaging disabled, then reports public API deltas. No SQL or
browser session; no hosted runner. The PR remains Draft; master unchanged.


## Findings from initial run #42202344420

The **four core builds succeeded**. The metadata probe itself completed
and reported its PASS marker, but the workflow step subsequently raised a
*false failure* because it inspected the inherited `$LASTEXITCODE`
after running a pure PowerShell script. This does not indicate a product
compilation or API failure. That stale-exit-code guard is now removed;
PowerShell script errors remain terminating.

Compiled public API inventory (type names and public method/arity pairs):
- net48: **124 exported Passero types / 1579 entries**.
- net8: **123 types / 1549 entries**.
- net9: **123 types / 1549 entries**.
- net10: **123 types / 1549 entries**.
- net9 and net10 have **zero differences** relative to net8.
- net48 has **zero missing entries and 30 target-only entries**. All 30
  are the net48-only `Passero.Framework.Base.PasseroEf6DbContext` type
  plus its public constructors/methods/accessors; this is the intended
  EF6-specific surface.

This is a **name/arity comparison**, not proof that method parameter
types, generic constraints or binary signatures are byte-for-byte
identical. The final CI run after fixing the false workflow guard must
complete before the audit is marked green.


## Final CI certification

[GitHub Actions run #42202643992](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42202643992)
completed **SUCCESS** on source commit
`d048878c826f65de0806f6679980baf2688a564d`.
Four Passero.Framework builds (net48/net8/net9/net10) passed; the
metadata inventory confirmed:
- modern .NET 8/9/10 type/member names and parameter counts: identical;
- net48: one intentionally target-only EF6 type with 29 public
  constructors/methods/accessors; no missing common API names.
This does not certify identical parameter types, return types, or
binary loading, which remain outside this coarse inventory.
All work was performed by one Windows self-hosted job. No release,
merge, or GitHub-hosted runner.
