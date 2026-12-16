# Passero.Framework.40 — integrazione Fasi 11–16 senza merge

Data: 6 novembre 2026. Autore: Gabriele Del Giovine.
(c) Gabriele Del Giovine 2026.

- **Base:** `master` @ `3673deb3cafb704d7b672a0a8e6f095a10637d11`.
- **Branch:** `audit/integration-f11-f16`; PR Draft; nessun merge.
- **Composizione:** modifiche alle PR Draft #5, #6, #7, #8, #9 e #10.
- **Nessuna collisione di path** fra le sei PR.
- **Esclusione:** nessun file sotto `PasseroFormGenerator/` viene modificato.
  La PR individuale #6 include un aggiornamento al tester del generatore che
  non fa parte di questo consolidamento; non integrare #6 come tale per il
  rilascio ristretto senza averne adattato il perimetro.
- Wisej.NET della release: **4.1.x esclusivamente**, senza supporto 3.5.
- Le sei workflow individuali conservano le loro funzioni ma saltano
  i rispettivi job sulla sola PR di integrazione. Un unico job
  `integration-offline` utilizza `runs-on: [self-hosted, Windows]`.
- Gate: restore con NU1608 fatale, tutti gli xUnit (minimo 171),
  runtime probe quattro target, publish Wisej quattro target, binding
  reale .NET Framework 4.8, confronto API, `.nupkg` locali di Framework,
  Controls, FRReports, SSRSReports.
- Nessuna credenziale SQL / test SQL LIVE / modifica al database.
- Nessuna pubblicazione su NuGet.org o feed privati.

**Non dichiarare una release pronta prima del completamento del gate**.

Rischi esterni al gate: test browser sessione Wisej reale, isolamento
multiutente dei lettori barcode (`SerialBarcodeReaderHub` statico);
il contratto `AuthenticatedSecuritySession.CurrentIdentityResolver`
deve evitare callback che catturino identità di una singola sessione.
Il generatore di form è escluso senza essere un blocco per questa release.


## Esito gate pre-merge — PASS

- **GitHub Actions run:** https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42205369401
- **Commit di codice verificato:** `7144ab00ffcefa4b1b23cf178a8bef709fcf4182`
- **Conclusione:** SUCCESS; runner Windows self-hosted, job unico.
- Wisej.NET 4.1.7: **PASS** su 25 progetti nel perimetro (generator escluso).
- Restore NuGet con `NU1608` elevato a errore: **PASS**.
- Full xUnit offline .NET 8: **171/171 PASS**.
- Runtime probe: **8/8 PASS per ciascuno** di net48/net8.0/net9.0/net10.0,
  quindi **32/32** controlli runtime.
- Pubblicazione demo Wisej.NET e verifica asset essenziali: **4/4 PASS**.
- Binding dipendenze con eseguibile CLR .NET Framework 4.8: **PASS**.
- Inventario API: net8/net9/net10 senza differenze per nomi/arity;
  net48 aggiunge il tipo intenzionale `PasseroEf6DbContext`.
- Packaging **solo locale**, senza pubblicazione su feed: `Passero.Framework`,
  `Passero.Framework.Controls`, `Passero.Framework.FRReports`,
  `Passero.Framework.SSRSReports`: **4/4 PASS** con librerie
  net48/net8.0/net9.0/net10.0 presenti.
- Tutti gli altri workflow di fase su questa PR: job **SKIPPED**;
  nessuna esecuzione su GitHub-hosted.

**Il gate offline è certificato; la release generale NON è ancora
certificata**, poiché rimangono i test Wisej.NET in sessioni browser reali,
l'isolamento multiutente di `SerialBarcodeReaderHub`, e la verifica
dei metadati di distribuzione (license/provenance/SBOM) e dei consumer.

La compilazione continua a segnalare warning di API crittografiche
obsolete (`SYSLIB0021`, `SYSLIB0023`, `SYSLIB0060`) e di
`WebRequest/WebClient` (`SYSLIB0014`). Non hanno causato fallimenti
nel gate, ma meritano una revisione di sicurezza e modernizzazione prima
della release definitiva.

Questa appendice documentale è successiva al commit di codice già
verificato e non ne modifica i binari o i test.
