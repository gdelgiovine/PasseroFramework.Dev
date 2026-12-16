# Fase 22.2 — Revisione funzionale QBE e controlli (PR #16)

**Autore:** Gabriele Del Giovine — (c) Gabriele Del Giovine 2026  
**Data:** 7 novembre 2026  
**Riferimento:** PR #16, branch `audit/phase22-controls-safe-audit`, base iniziale `master`.  
**Scopo:** analisi mirata e conservativa, senza cambiare il comportamento applicativo, senza database o browser LIVE, senza riaprire gli audit superati.

## 1. Esiti e grado di evidenza

La CI preesistente della PR #16 ha confermato il fix ai parametri di `DbLookUpTextBox` e la correzione del getter privato `QBEForm<T>.Repository`. Il gate del commit `ccd5b95ff05d8d0b0ca26cc8bbb597871f991f15`, run [42356299060](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42356299060), è terminato **SUCCESS** (test xUnit .NET 8 e build della demo net48/net8/net9/net10).

I rilievi seguenti sono confermati per *lettura statica del codice*, non costituiscono test runtime/browser/SQL LIVE.

## 2. QBEForm<T> — conservazione del provider e della connessione

Sorgente: `Passero.Framework.Controls/QBEForm/QBEForm.cs`.

- `QBEForm()` mantiene il repository Dapper inizializzato nel campo `mRepository`.
- `QBEForm(IDbConnection, Form)` inizializza esplicitamente il repository Dapper: uso coerente con gli esempi storici.
- `QBEForm(IPasseroDbContext, Form)` distingue `EntityFrameworkCore`, `EntityFramework6`, `EntityFramework` e il percorso Dapper; costruisce un `EfRepository<T>` o `Repository<T>` coerente con il contesto.
- `InternalRepository` permette l'iniezione di `IPasseroRepository<T>`; il getter privato `Repository` della PR #16 ora non effettua più il cast restrittivo a Dapper.
- **Anomalia riproducibile dal codice:** il setter pubblico `DbConnection` esegue sempre `Repository = new Repository<T>()` prima di impostare la connessione. L'assegnazione dopo `InternalRepository = ef/custom` sostituisce il provider e perde le relative policy/stato.
- **Vincolo architetturale importante:** `EfRepository<T>.DbConnection.set` lancia intenzionalmente `NotSupportedException`: la connessione è gestita dall'`IPasseroDbContext`. Non sostituire ciecamente l'attuale setter con `Repository.DbConnection = value` per tutti i provider.

**Decisione:** nessun cambio di setter in PR #16. Prima di intervenire definire un contratto esplicito per:
1. proprietà del repository e lifetime;
2. percorso Dapper con `IDbConnection`;
3. percorso EF con `IPasseroDbContext` (nessuna riassegnazione autonoma della connessione);
4. provider personalizzato, sostituzione/iniezione e ordine delle assegnazioni;
5. comportamento in caso di transizione non supportata: errore esplicito e *nessuna mutazione parziale*, non conversione silenziosa in Dapper.

Matrice di test richiesta (offline, con fake; poi smoke DB read-only): costruttore senza argomenti, costruttore `IDbConnection`, costruttore `IPasseroDbContext` Dapper, `IPasseroDbContext` EF, `InternalRepository` custom; getter e setter di `DbConnection` prima/dopo iniezione; identità del repository, propagazione di `ProviderFeatures`, security policy, disposal/ownership della connessione.

## 3. QBEForm<T> — QueryGrid / QueryBuilder e SQL

Sorgenti: `QBEForm.cs` (`BuildQuery3`, `DoQuery`), `Passero.Framework.Controls/QueryBuilder/QueryBuilderControl.cs` (`GetParameterizedSqlWhere`, `ComposeSqlQuery`, `LoadQueryFromSql`).

- Il percorso QueryGrid compone `SQLQuery` con filtri parametrizzati, query di base e `BaseDbParameteres`; la costruzione può aggiungere `WHERE`, `UNION` e `ORDER BY`.
- Il percorso QueryBuilder di `DoQuery()` richiama `BuildQuery3()`, prende `SQLQuerySelector`, recupera `WhereClause` dal builder e, se non vuota, concatena `SQLQuerySelector + " WHERE " + WhereClause`. Il risultato diventa potenzialmente sintatticamente invalido se `SQLQuerySelector` contiene già `WHERE`, `ORDER BY` oppure `UNION`.
- `DoQuery()` passa al repository soltanto `DictionaryToDynamicParameters(sql.Parameters)` ottenuti dal builder, non direttamente `SQLQueryParameters` da `BuildQuery3()`.
- `GetParameterizedSqlWhere()` incorpora i suoi `DefaultSQLQueryParameters`, ma `QBEForm` non configura tale proprietà nel proprio flusso: quando la query di base richiede parametri, questi possono non essere trasmessi nel percorso QueryBuilder.
- Il builder ha inoltre una propria `ComposeSqlQuery` che concatena `AND`/`WHERE` al fondo della query: non è un parser SQL e non gestisce in modo generale `ORDER BY`, `GROUP BY`, CTE, `UNION` e subquery.
- `LoadQueryFromSql` esclude esplicitamente dall'estrazione della singola `WHERE` i casi con `UNION`: preservare o ridefinire questa semantica prima di modificare i percorsi.

**Decisione:** non aggiungere string replacement, regex SQL o concatenazioni correttive senza specifica dei dialetti e suite di caratterizzazione. Non assumere che tutti i `WHERE` contengano solo filtri applicativi: i parametri di base possono rappresentare vincoli di sicurezza/tenant e non devono essere persi.

Test da introdurre nella revisione dedicata:
- `SELECT` senza `WHERE`; `WHERE` preesistente; `ORDER BY` e `GROUP BY`; CTE e `UNION` (almeno verifica rifiuto esplicito/no query invalida).
- `BaseSQLQuery` con `@Tenant` obbligatorio, con/senza filtro UI; verificare che l'argomento raggiunga `GetItems` in entrambi i modi QBE.
- collisioni dei nomi tra parametri base e filtri; mantenere valori, tipi e direzione ove richiesti.
- testo con apostrofi e caratteri speciali: nessuna interpolazione SQL.
- parità Dapper / EF sullo stesso `SELECT` reale con dati read-only e autorizzazione esplicita.
- eccezioni/failure nelle query: niente risultati parziali scambiati per riusciti.

## 4. Controlli con rischio residuo — ambito separato

### GDGTextBox — enforcement

Il metodo `ApplySecurityRules()` contiene solo codice commentato. I flag `EnableVisibilityCheck` e `EnableEditabilityCheck` e le liste degli utenti **non attivano enforcement**. Non usarli come ACL: permessi e filtri dei dati devono rimanere nei repository/servizi; la UI può soltanto rifletterli tramite policy generiche già governate, senza scrivere logica di sicurezza direttamente nelle View. Non modificare il significato di questi flag in PR #16 senza migrazione e test session-isolation.

### VideoImageAcquireForm — download lato server

`DownloadFileFromWeb(txt_SourceURL.Text)` effettua richieste server-side a URL non vincolate a HTTP(S), seguite da un secondo download mediante `WebClient.DownloadFile`. Non vi sono limiti locali espliciti per risoluzione delle destinazioni, redirect, timeout, dimensione o cleanup garantito; la prima `WebResponse` non è disposta. L'input remoto può esporre una superficie SSRF se raggiungibile da utenti non fidati. Inoltre nel ramo video web viene consultato `mFile_ContentType` anziché `mWeb_ContentType`.

Richiesta una PR distinta per policy delle destinazioni (allowlist/risoluzione DNS/IP e redirect, endpoint privati/loopback/link-local), singola richiesta, timeout e size limit anche senza `Content-Length`, cleanup temporanei, MIME effettivo, e test rete isolati. Non introdurre una soluzione parziale basata solo sul controllo dello schema URI.

### CameraForm / altri

`CameraForm` contiene chiamate `FileName.Replace(...)` senza assegnare il valore restituito, ma il flusso di acquisizione richiede browser Wisej 4.1 e hardware per poterlo certificare. `TextBoxFramed`/`Layout` richiedono test reali DPI/font/resize. Gli audit già superati di `DataNavigator`, barcode/sessioni e `ModelSecurityViewBinder` non vengono riaperti.

## 5. Piano di accettazione / governance

- **PR #16:** mantenere **Draft**, cambiamenti già testati + audit documentale. Nessun merge automatico, nessuna release, nessuna modifica a `PasseroFormGenerator`.
- **Revisione successiva QBE:** separare prima il contratto di repository/connessione, poi la costruzione query e la propagazione dei parametri. Predisporre test isolati con fake `IPasseroRepository<T>` che registri la SQL e i `DynamicParameters`, senza SQL live nei gate automatici.
- **Revisione successiva download:** isolare il client HTTP con policy configurabile e test locale senza contattare host pubblici.
- **CI/economicità:** un gate mirato su Windows self-hosted, senza workflow doppi; non innescare suite full e SQL live senza necessità. I test di browser/DB/hardware vanno certificati come `NOT RUN` fino all'esecuzione effettiva.
- Non dichiarare superata la compatibilità SQL EF, l'isolamento di sessione nel browser o la mitigazione SSRF sulla base della sola compilazione.

**Esito della Fase 22.2:** audit statico completato; aree di rischio riproducibili identificate e delimitate. Nessuna correzione funzionale applicata in questa fase per evitare regressioni non coperte dai test.
