# Compatibilità .NET Framework 4.8 — Microsoft.Bcl.AsyncInterfaces e Microsoft.Bcl.TimeProvider

**Autore:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Dipendenze effettive

L'assembly `Passero.Framework` usa `Microsoft.Data.SqlClient 7.1.1`, dichiarato compatibile con .NET Framework 4.6.2 e successivi. La sua catena transitiva su `net48` include `Microsoft.Bcl.TimeProvider`, che dipende a sua volta da `Microsoft.Bcl.AsyncInterfaces`.

Nel run di CI `41824920259`, la risoluzione effettiva per `net48` è stata:

| Package NuGet | Versione del package | Assembly version osservata |
| --- | --- | --- |
| Microsoft.Bcl.AsyncInterfaces | 10.0.9 | 10.0.0.9 |
| Microsoft.Bcl.TimeProvider | 8.0.1 | 8.0.0.1 |
| Microsoft.Data.SqlClient | 7.1.1 | 7.0.0.0 |

Le versioni NuGet e assembly **non** sono intercambiabili: il binding CLR utilizza la versione assembly. Differenze tra le due famiglie di pacchetti non indicano necessariamente incompatibilità; occorre verificare le effettive dipendenze, il caricamento e la copia locale.

## Verifica runtime (non soltanto compilazione)

Il progetto `tests/Passero.Framework.Net48.DependencyProbe/` è un eseguibile **net48**:

1. Ripristina il grafo NuGet con `dotnet list ... package --framework net48 --include-transitive`.
2. Compila l'EXE con `AutoGenerateBindingRedirects=true` e `GenerateBindingRedirectsOutputType=true`.
3. Esegue realmente su CLR .NET Framework e carica `Microsoft.Bcl.AsyncInterfaces`, `Microsoft.Bcl.TimeProvider`, `Microsoft.Data.SqlClient` e `Passero.Framework`.
4. Verifica che gli assembly risultino nella directory dell'applicazione (non risolti accidentalmente da altre directory/GAC).
5. Sul runner self-hosted con SQL Server esegue un `SELECT COUNT(*) FROM dbo.authors` nel database `pubs`, senza alcuna scrittura.

**Esito del job dedicato**: `NET48 DEPENDENCY PROBE: PASS` e `PASS net48 Microsoft.Data.SqlClient read-only pubs connection`.

[Workflow CI](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/41824920259).

## Considerazioni per i consumer

- I binding redirect del Framework sono una responsabilità dell'**eseguibile host**, non della DLL `Passero.Framework`. Verificare il file `nomeapp.exe.config` o `web.config` dell'applicazione reale (Wisej / Windows Forms / ASP.NET classico).
- `AutoGenerateBindingRedirects` sul progetto libreria non garantisce che l'app host includa automaticamente tutti i redirect richiesti; per il nuovo programma di smoke sono abilitate le proprietà nel progetto **EXE**.
- Un'applicazione esistente che usa versioni differenti di `System.Threading.Tasks.Extensions`, `System.Memory`, `System.Buffers` o `System.Runtime.CompilerServices.Unsafe` può ancora avere problemi di binding. La CI copre un host pulito, non ogni combinazione di pacchetti presente nelle applicazioni consumer.
- In caso di `FileLoadException` o `FileNotFoundException`, verificare prima la versione reale dell'assembly, il grafo NuGet risolto, il contenuto del `bin` e il redirect nell'host. Non imporre downgrade arbitrari dei pacchetti BCL per aggirare il sintomo.
- Il job non certifica la distribuzione in IIS, ASP.NET classico o Wisej.NET e non verifica installazioni legacy che utilizzano `packages.config`: servono prove dedicate al tipo di host.

**Governance:** modifiche soltanto nel repository privato `PasseroFramework.Dev`, PR #1 Draft e nessun merge.
