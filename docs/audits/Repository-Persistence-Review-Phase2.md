# Passero.Framework Repository<T> — persistenza e sincronizzazione, fase 2

**Data:** 4 novembre 2026  
**Autore:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026  
**Ambito:** sviluppo su repository privato e PR Draft; nessun merge pubblico.

## Problemi riscontrati e corretti nel branch di sviluppo

### R-11 — DELETE sincronizzato tramite confronto di tutti i campi (alta)
`SyncAfterDelete` identificava gli elementi nella raccolta tramite `Utilities.ObjectsEquals` (equivalenza completa dei valori). Un oggetto detached con la stessa chiave primaria e campi non chiave diversi poteva essere eliminato da SQL Server ma lasciato nella raccolta applicativa.

**Correzione**: confronto di tutte le componenti della primary key (`EntityPrimaryKeys`); rimozione dello shadow corrispondente, indice corrente riallineato, modello e ViewModel aggiornati. Test di regressione: eliminazione detached, eliminazione del record selezionato e chiave composta con prima componente uguale.

### R-12 — UPDATE con shadow di un altro modello (critica)
`CreateUpdateParameters(Model)` usava `_ModelItemShadow` senza verificare se appartenesse al modello passato. Nel caso di un UPDATE su un oggetto diverso da quello selezionato, il `WHERE` poteva utilizzare le chiavi del record corrente. Il risultato poteva essere un UPDATE della riga sbagliata.

**Correzione**: `ResolveUpdateShadow` associa lo shadow al modello tramite identità dell'istanza nella raccolta; un modello detached non può ereditare lo shadow della selezione. Gli overload storici `UpdateItemEx(Model, ModelItemShadow)` e `UpdateItemExAsync` passano ora lo shadow originale come argomento privato, senza modificare temporaneamente il `ModelItemShadow` condiviso. Per i detached viene usata la stessa chiave del modello; le modifiche alla PK su modelli detached richiedono uno shadow originale esplicito. `SyncAfterSingleUpdate` aggiorna soltanto gli shadow riferiti alla medesima istanza.

**Test**: modello detached B mentre la selezione è A; modello della raccolta con PK corrente B2 e shadow originario B; entrambi controllati sul parametro `au_id_shadow` senza accesso SQL. Aggiunta inoltre una verifica LIVE su tabella `#temp` che esegue un UPDATE detached con chiave composta e controlla che la riga A selezionata non venga alterata. La transazione è sempre annullata tramite rollback.

## Criticità ancora aperte e decisioni progettuali

### R-13 — Atomicità delle operazioni batch (critica)
`InsertItems[Async]`, `UpdateItems[Async]` e `DeleteItems[Async]` iterano i comandi ADO.NET. In assenza di una transazione esplicita, un errore alla riga N può lasciare N−1 righe già confermate, mentre l'operazione complessiva restituisce Failed.

**Scelta da definire**: batch atomico per impostazione predefinita oppure successo parziale intenzionale e rendicontato. L'opzione più sicura per applicazioni gestionali è atomicità, con esplicita modalità partial-commit per casi specializzati. L'implementazione deve rispettare le transazioni esterne e il provider SQL effettivo.

### R-14 — Stato applicativo prima del COMMIT (critica)
Nei batch, `SyncInsertedModelState`, aggiornamento degli shadow e `SyncAfterDelete` possono modificare `ModelItems` e snapshot **prima** che una transazione esterna venga confermata. Se il chiamante esegue `Rollback`, il database viene ripristinato ma lo stato in memoria resta divergente.

**Scelta da definire**: modello Unit of Work con stato `PendingCommit`, applicazione differita degli shadow solo dopo commit o invalidazione/ricaricamento obbligatorio dopo rollback. Una semplice transazione interna sui comandi SQL non risolve automaticamente il tracking degli oggetti.

### R-15 — Concorrenza ottimistica in Repository (alta)
Le query UPDATE/DELETE generate usano la chiave primaria ma non includono per impostazione predefinita un token `rowversion`. Una riga può essere aggiornata da due operatori senza rilevamento di sovrascrittura. La suite SQL separata dimostra EF Core `[Timestamp]` e UPDATE Dapper con token esplicito, **non** la sicurezza concorrenziale delle API Repository.

### R-16 — Comportamento con un UPDATE senza righe affette (media/alta)
`UpdateItem` restituisce Warning se l'UPDATE modifica zero righe: l'assenza di righe potrebbe significare un record eliminato, una chiave originale errata o un conflitto di concorrenza. La diagnostica dovrebbe distinguere il caso senza esporre SQL o credenziali nei log.

## Pianificazione dei test LIVE

Test futuri in tabelle temporanee SQL Server, sempre senza modificare `pubs`:
1. INSERT batch con errore alla seconda riga e rollback: verificare zero righe persistite dopo errore.
2. UPDATE batch con errore alla seconda riga e rollback: verificare entrambe le righe originali.
3. DELETE batch con violazione di vincolo e rollback: verificare zero eliminazioni persistenti.
4. Stato `ModelItems`, `ModelItemsShadow` e `ModelItemShadow` coerente con COMMIT/ROLLBACK.
5. UPDATE su oggetto detached quando è selezionata una riga diversa, con controllo delle righe affette.
6. UPDATE concorrenti con controllo di `rowversion` ed errore specifico di concorrenza.

## Stato di certificazione

Le correzioni R-11/R-12 sono state aggiunte con unit test mirati; **non dichiararle certificate finché l'ultimo workflow sullo SHA corrente non sarà concluso**. L'esecuzione precedente prima di queste modifiche rimane la baseline verde. Nessun merge autorizzato.


## Fase 2 — correzioni conservative (4 novembre 2026)

**Vincolo progettuale:** mantenere `Repository<T>` leggero e indipendente dal provider; correggere solo difetti capaci di generare modifiche non volute o persistenza parziale. Non introdurre un secondo Unit of Work e non imporre il `rowversion` di SQL Server.

- **Operazioni singole:** continuano a usare Dapper e l'eventuale `IDbTransaction` del chiamante, senza creare nuove transazioni. Come nei normali change tracker, dopo un rollback esterno il chiamante deve ricaricare lo stato applicativo interessato.
- **Batch con transazione del repository:** BEGIN/COMMIT/ROLLBACK sull'astrazione ADO.NET, senza dipendere dal provider SQL Server. Restano all-or-nothing per impostazione predefinita.
- **Batch con transazione esterna:** nessun commit della transazione del chiamante. Il rollback locale tramite savepoint è attualmente implementato soltanto per `Microsoft.Data.SqlClient.SqlTransaction`; su altri provider l'operazione viene **rifiutata prima di eseguire DML**. Questa è una limitazione esplicita, non un'autorizzazione al successo parziale: i normali comandi singoli e i batch con transazione propria rimangono disponibili per gli altri provider.
- **UPDATE batch:** gli shadow vengono associati all'istanza tracciata, non all'indice della sequenza passata. Una lista riordinata, un sottoinsieme o un modello detached non può alterare lo shadow di un'altra entità.
- **Dopo il COMMIT del repository:** se la sincronizzazione delle collezioni applicative fallisce, `ExecutionResult` segnala `Warning` e comunica che la scrittura è già stata confermata, così da evitare un retry erroneo che potrebbe duplicare le operazioni.
- **Concorrenza ottimistica:** il controllo automatico del `rowversion` SQL Server, sperimentato durante l'audit, è stato rimosso. L'eventuale contratto di token di concorrenza configurabili deve essere progettato e testato separatamente, con un approccio portabile; non è stato certificato in questa fase.

**Regressioni introdotte:** test LIVE su tabella temporanea SQL Server per l'UPDATE di un sottoinsieme riordinato e per una sincronizzazione shadow deliberatamente fallita dopo commit. Finché la CI del commit corrente non conclude, questi controlli sono **aggiunti, non ancora certificati PASS**.
