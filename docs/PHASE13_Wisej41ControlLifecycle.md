# Phase 13 — Wisej.NET 4.1.x UI lifecycle

**Date:** 2026-11-06  
**Author:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## F13-01 — DataNavigator event subscriptions

The previous active DataGridView retained `Click` and
`SelectionChanged` subscriptions after navigation switched to another
ViewModel or grid. New-grid-only removal cannot remove old-grid handlers.
Both DataGridView and DataRepeater setters now detach their previous
control and subscribe to their replacement exactly once.
Switching between grid and repeater clears the inactive control.
A stale event sender is ignored.

## F13-02 — ViewModel lifecycle

The previous ViewModel retained `DataNavigator` after a switch. It is
now detached when still pointing to the current navigator. Navigator
disposal detaches the active backlink and control subscriptions but
does **not** dispose caller-owned ViewModels, grids, repositories or
database connections.

## Scope and test boundaries

Wisej.NET **4.1.x only**; Wisej 3.5 is unsupported.
Focused xUnit offline tests cover repeated activation, switching
and disposal. These do **not** certify browser postback or multi-session
behavior. One PR-triggered Windows self-hosted smoke validates tests on
net8 and Controls compilation on net48. No DB or hosted runner jobs.

The process-static `SerialBarcodeReaderHub` remains a separate
session-isolation risk; its public broadcasting API has no session
context. Correct it only with explicit safe design and dedicated tests.


## Verified CI — 6 November 2026

[Run #42201339488](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42201339488)
completed **SUCCESS** on production code SHA
`ed4dc65cff9d87692f08fca77d54d9c8def256cf`.
- xUnit targeted `DataNavigatorLifecycleTests`: **3/3 PASS** (.NET 8).
- `Passero.Framework.Controls` build on `net48`: **PASS**.
- All jobs ran on the Windows self-hosted runner.
- No SQL LIVE or real browser session was executed, so browser postback
  and multi-user Web session behavior are **not** declared certified.

This documentation-only append does not modify the validated code.
