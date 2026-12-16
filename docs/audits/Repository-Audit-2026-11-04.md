# Analisi tecnica di `Repository<T>` — fase 1

**Autore:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026  
**Ambito:** repository privato `PasseroFramework.Dev`, branch `test/model-runtime-characterization`, PR #1 Draft. Il repository pubblico non è coinvolto.

## Perimetro

File principali:
- `Passero.Framework.Base.Repository.Core.cs`, `Metadata.cs`, `State.cs`, `Query.cs`
- `Repository.Insert.cs`, `Update.cs`, `Delete.cs`, `Transactions.cs`
- generazione SQL condivisa in `Passero.Framework.Utilities.SqlCommands.cs`.

Il componente `Repository<T>` incapsula contemporaneamente accesso Dapper/ADO.NET, costruzione SQL, modello corrente, lista e shadow, navigazione, gestione errori e autorizzazioni. **Le modifiche a dati persistenti e agli snapshot in memoria devono essere analizzate separatamente:** una transazione SQL non garantisce automaticamente il ripristino dello stato del Repository in caso di rollback.

## Difetti confermati e correzioni introdotte

| ID | Gravità | Problema originario | Correzione/test |
| --- | --- | --- | --- |
| R-01 | Alta | `CurrentModelItemIndex` usa una verifica invertita dei limiti e non aggiorna il modello corrente per gli indici validi. | Validazione prima di modificare lo stato; modello corrente sincronizzato. Test `RepositoryStateTests`. |
| R-02 | Alta | `MoveToIndex()` sposta `ModelItem` ma lascia lo shadow del record precedente: il `WHERE` dell'UPDATE potrebbe usare la chiave sbagliata. | Sincronizzazione dello shadow per posizione con clonazione indipendente. Test navigazione. |
| R-03 | Alta | `UpdateItem[Async]` e update batch sostituiscono gli shadow con riferimenti ai modelli modificabili. | Clonazione dello snapshot aggiornato dopo successo. |
| R-04 | Alta | `GetItems[Async]` / `ReloadItems` non puliscono `ModelItem` e shadow per risultati vuoti. | Pulizia modello, shadow e indice. LIVE su `pubs`: letture sync/async vuote PASS, senza scrivere dati. |
| R-05 | Alta | La generazione del `WHERE` per UPDATE riconosce solo `Key/ExplicitKey` Dapper, non `[Key]` DataAnnotations. | `Utilities.IsModelPrimaryKey()` condiviso; regressione del SQL generato, inclusa chiave DataAnnotations-only. |
| R-06 | Alta | `ExecuteInTransactionScope` ritenta qualunque eccezione, comprese quelle applicative non transitorie. | Retry limitato a SQL Server deadlock 1205; argomenti e connessione validati. LIVE: eccezione applicativa eseguita una sola volta PASS. |
| R-07 | Media | `UndoChanges()` restituisce sempre `false` anche dopo ripristino. | Restituisce il reale esito del ripristino, che usa uno shadow indipendente. |
| R-08 | Media | `GetModelItemsAt` dereferenzia la lista null e non segnala tutti gli indici invalidi. | Risultato Failed per indici invalidi, senza eccezioni spure. |
| R-09 | Media | `ResetModelItems` / `ResetModelItem` lasciano indici e snapshot incongruenti. | Azzeramento coerente dei riferimenti. |
| R-10 | Media | `SetModelItemsShadow` può mantenere il riferimento del modello corrente a uno shadow del precedente result set. | Allineamento del selected snapshot e della vista a ogni refresh. |

## Problemi da approfondire prima di dichiarare certificato l'intero Repository

1. **Batch e atomicità (alta).** `InsertItems`, `UpdateItems` e `DeleteItems` iterano le righe senza avviare una transazione quando il chiamante non ne fornisce una. Un errore a metà ciclo può lasciare parte del batch scritta. Definire un contratto esplicito: batch atomico per default oppure `partial success` dichiarato e gestito; aggiungere test LIVE in `#temp`.
2. **Shadow riferito a un altro modello (alta).** `UpdateItem(Model)` può usare `_ModelItemShadow` della selezione corrente anche quando l'argomento `Model` non corrisponde al modello corrente. Lo snapshot va associato all'identità del modello da aggiornare, senza inferenze per posizione non verificate.
3. **Sincronizzazione DELETE (media/alta).** `SyncAfterDelete` usa `Utilities.ObjectsEquals` sull'intero oggetto; un'istanza distinta con la stessa primary key potrebbe essere eliminata nel database ma rimanere nella lista in memoria. Preferire matching per key (anche composita) e test di regressione.
4. **Stato in memoria dopo rollback (alta).** INSERT e UPDATE aggiornano subito `ModelItems` e shadow anche quando ricevono una transazione esterna non ancora confermata. In caso di rollback il Repository può divergere dal database. Servono semantiche di Commit/Rollback esplicite o refresh/invalidation del modello.
5. **Concorrenza (alta).** I comandi UPDATE/DELETE generati non includono un token `rowversion`: la protezione ottimistica esiste solo se esplicitamente aggiunta. Nella suite separata Dapper l'UPDATE guarded funziona, ma `Repository<T>` non è ancora certificato per optimistic concurrency.
6. **Risultati ed eccezioni (media).** Uniformare `LastExecutionResult`, conteggi, `ResultCode`, comportamento `ThrowException`/Silent e gestione delle chiamate async; determinare il contratto in caso di errore parziale.
7. **Identità e multi-provider (media).** Verificare `GetIdentityFragment` per modelli DataAnnotations-only, senza PK, chiavi composite, e dialect differenti da SQL Server.
8. **Responsabilità del componente.** Separare, almeno concettualmente, persistenza, unit-of-work/transazioni, tracking/snapshot e navigazione. Non richiede un refactoring totale per il test, ma occorre evitare dipendenze implicite tra questi ruoli.

## Stato CI

- Baseline precedente: .NET Framework 4.8, .NET 8/9/10; xUnit 28/28; SQL `pubs` read-only 8/8; SQL temporary CRUD/anomalie/concorrenza 18/18.
- Fase Repository: regression tests aggiunti; snapshot e navigazione, validazione del `WHERE`, retry transazioni e letture LIVE su `pubs`.
- **La certificazione della fase Repository va riferita solo al workflow che esegue l'ultimo commit**, non ai precedenti workflow verdi. Verificare l'ultima esecuzione GitHub Actions prima della chiusura della fase.

## Governance

Non eseguire merge autonomamente. Mantenere PR #1 in Draft. Non apportare modifiche al repository pubblico. I test SQL LIVE devono rimanere read-only o usare soltanto tabelle temporanee con rollback/cleanup.
