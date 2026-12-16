# Passero.Framework.40 — Fase 12: dependency graph NuGet

**Data:** 6 novembre 2026  
**Autore:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026  
**Repository:** `gdelgiovine/PasseroFramework.Dev` (privato)  
**Baseline:** master `3673deb3cafb704d7b672a0a8e6f095a10637d11`  
**Piattaforma UI:** **Wisej.NET 4.1.x esclusivamente**; Wisej.NET 3.5.x non supportata.

## Stato ereditato — già certificato

- Versioni principali condivise in `Directory.Build.props`, senza introdurre
  `PackageReference` in progetti che non le utilizzano.
- Wisej.NET `Wisej-4` versione `4.1.7`, estensioni `4.1.7`.
- Gli smoke test delle risorse `.NET Framework 4.8`, il publish demo
  net48/net8/net9/net10 e gli assembly redirect per
  `System.Resources.Extensions` e `Microsoft.Bcl.AsyncInterfaces`
  sono già passati nella run
  https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42184267609 .
- Non ripetere né rifattorizzare le fasi 1–11 senza un'evidenza nuova.

## Difetto verificato dai log — NU1608

La run precedente (#42184267609) registra `NU1608` nei progetti
`PasseroDemo.Views` e `PasseroDemo.Application` per quattro TFM:
`Microsoft.CodeAnalysis.CSharp 4.0.1` richiede
`Microsoft.CodeAnalysis.Common (= 4.0.1)`, mentre la dipendenza risolta
è `4.8.0` o `5.0.0`.

Queste sono versioni **transitive**: nessuno dei due progetti dichiara
una `PackageReference` diretta a `Microsoft.CodeAnalysis.CSharp`.
Non forzare `Microsoft.CodeAnalysis.Common` alla versione `4.0.1` e
non sopprimere `NU1608` fino all'identificazione della catena esatta.

La documentazione NuGet spiega che `NU1608` rileva una versione risolta
oltre il vincolo dichiarato da un pacchetto dipendente. La correzione
deve preservare compatibilità binaria, non semplicemente zittire il warning:
https://learn.microsoft.com/en-us/nuget/reference/errors-and-warnings/nu1608 .

## Controllo diagnostico mirato

`.github/workflows/phase12-dependency-graph.yml`:
- verifica `Wisej-4 4.1.x` e nessun package `Wisej-3` nei progetti;
- esegue **un solo restore**, senza compilare la soluzione;
- usa `dotnet nuget why` su `Microsoft.CodeAnalysis.CSharp` e
  `Microsoft.CodeAnalysis.Common` in due progetti e quattro TFM;
- mostra le versioni transitive risolte per .NET 8;
- funziona **solo su Windows self-hosted**, senza trigger push,
  senza credenziali SQL e senza mutazioni dei dati.

### Esiti da registrare

1. Quale ramo del grafo introduce CSharp `4.0.1`?
2. Quale introduce Common `4.8.0` e `5.0.0`?
3. È possibile correggere aggiornando il package sorgente in modo
   compatibile con Wisej 4.1.x e tutti i TFM?
4. Confermare restore/build effettivo dopo **la sola correzione motivata**.

## Ulteriori osservazioni, non automaticamente difetti

- `Passero.Framework.Controls.csproj` contiene ancora
  `System.ComponentModel.Primitives 4.3.0`; non è dimostrato che questo
  sia la causa del problema storico `System.Resources.Extensions`.
  Valutarne l'utilità indipendentemente dal warning Roslyn.
- Le versioni di EF Core 8/9/10 sono deliberate e variano per target.
- L'ownership delle connessioni e le transazioni esterne sono già
  state caratterizzate nelle fasi 9–10.

## Governance

Branch di audit separato, PR Draft, **nessun merge** fino a decisione
esplicita. È ammesso un controllo diagnostico mirato sul runner
Windows self-hosted; evitare runner GitHub-hosted e suite SQL non pertinenti.


## Repository-wide Wisej 3 legacy reference discovered

The initial self-hosted diagnostic run #42199246077 exited at the explicit
Wisej 4-only guard, before any NuGet restore or `dotnet nuget why` call:
`PasseroFormGenerator/PasseroCodeGeneratorTester/PasseroCodeGeneratorTester.csproj`
still referenced `Wisej-3 3.5.29`. Its legacy .NET Framework 4.8 WebApplication
project file is not part of the main demo builds and must not be treated as
already runtime certified.

The package reference is now changed to
`$(Solution_WisejNETFamily)` / `$(Solution_WisejNETVersion)`
(Wisej-4 / 4.1.7). No compatibility shim, Wisej 3 package, or 3.5 test target
is reintroduced. Dedicated compilation/runtime checks of that classic IIS
WebApplication project remain a separate phase 13 task.


## Root cause confirmed by GitHub Actions #42199461174

The full dependency graph resolved successfully on the Windows self-hosted
runner. All modern TFM chains identify the direct dependency source as
`FastReport.OpenSource 2027.1.0 -> FastReport.Compat 2027.1.0 ->
Microsoft.CodeAnalysis.CSharp 4.0.1`. The same FastReport.Compat package
requests `Microsoft.CodeAnalysis.VisualBasic` with a minimum version.
`ReportViewerCore.NETCore 15.1.33` also brings
`Microsoft.CodeAnalysis.VisualBasic`.

The overall graph resolves VisualBasic and Common to `4.8.0` on net8/net9,
and `5.0.0` on net10, producing the CSharp 4.0.1/Common version mismatch.
`FastReport.Compat` has a **minimum** CSharp requirement (>= 4.0.1),
not a strict exact-version pin. See:
https://www.nuget.org/packages/FastReport.Compat/2027.1.0 .

### Minimal correction for validation

Add a direct `Microsoft.CodeAnalysis.CSharp` reference to the *FastReport
reporting library only*, with TFM-appropriate versions matching the
Common/VisualBasic versions already selected by NuGet:
- net8/net9: `4.8.0`;
- net10: `5.0.0`;
- net48: unchanged (the FastReport.Compat net462 asset has no dependencies).

The versions are shared MSBuild properties in `Directory.Build.props`.
Do not downgrade Common to 4.0.1 or modify Wisej.NET.

The PR diagnostic now treats NU1608 as an error, asserts package parity in
`project.assets.json` for the FastReport module and both demo projects, and
builds the demo on net8/net9/net10. Treat all changes as unverified until the
new workflow completes successfully. A browser-based FastReport preview
test still requires a real Wisej session.


### Refined after the first fail-fast restore (#42199941095)

Pinning only Roslyn CSharp was insufficient: when restoring the `FRReports`
project independently, `FastReport.Compat` also selected
`Microsoft.CodeAnalysis.VisualBasic 4.0.1`, creating a second `NU1608`
against `Common 4.8.0/5.0.0`. The isolated reporting library must therefore
pin **both** CSharp and VisualBasic to the same modern TFM-specific version.
The workflow retains `-p:WarningsAsErrors=NU1608`; the failed restore was a
valid diagnostic and not a product regression.


## CI validation — completed successfully (6 November 2026)

The **final code commit** `82b860c602e197d55bbc05e2d5623ac3cbd06a72`
passed GitHub Actions run
https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42200081140
on **Windows self-hosted**, with a single diagnostic job:
- Wisej 4.1.7-only guard: **PASS, all 28 projects** (the old Wisej-3
  `PasseroCodeGeneratorTester` package reference has been replaced).
- `dotnet restore` with `NU1608` treated as an error: **PASS**.
- Nine CSharp/Common/VisualBasic version comparisons from
  `project.assets.json`: **PASS** for the FastReport reporting library,
  Demo.Views, and Demo.Application on net8/net9/net10.
- Three targeted demo builds: **net8 PASS, net9 PASS, net10 PASS**.
- No SQL tests, browser session, or public-repository changes performed.
- The legacy code generator tester's full .NET Framework WebApplication
  build remains outside this diagnostic; the package reference was checked.

The initial CSharp-only change was not sufficient because the isolated
FastReport library also selected VisualBasic 4.0.1. Both language packages
are aligned to 4.8.0 on net8/net9 and to 5.0.0 on net10.

**Final status:** Phase 12 Roslyn `NU1608` issue corrected and verified
on the three modern TFMs. The existing net48 baseline is unchanged. The
PR remains Draft; no merge authorization has been given.
