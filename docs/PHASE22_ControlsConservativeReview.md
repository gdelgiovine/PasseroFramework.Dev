# Fase 22 — Audit conservativo di Passero.Framework.Controls

**Autore:** Gabriele Del Giovine — (c) Gabriele Del Giovine 2026
**Branch di base:** `master` @ `6257ae28bdee4c63323fdd220e5c2c6f9c44be3a`
**Wisej.NET:** solo 4.1.x. **PasseroFormGenerator** escluso.

## Modalità no-regression

Ispezione del sorgente, modifiche minime compatibili con le firme
pubbliche, test di caratterizzazione mirati e un unico gate Windows
self-hosted (test offline + compilazione demo 4 target), senza
SQL LIVE, dispositivi hardware LIVE, release o merge automatico.

## Priorità e inventario

- `DataNavigator`: precedenti F13 3/3 PASS su lifecycle Wisej; non riaprire.
- `SerialBarcodeReaderHub`: precedenti F19 6/6 PASS su isolamento sessioni; non riaprire.
- `ModelSecurityViewBinder`: validazione F21; non riaprire.
- `DbLookUpTextBox`: anomalia verificata. `EnsureSQLQueryValueMember`
  e `EnsureSQLQueryDisplayMember` copiavano i valori di tutti i
  `DbParameters` come `0`, ignorando il parametro configurato per
  una clausola `WhereClause`. Due sostituzioni circoscritte con
  `DynamicParameters.AddDynamicParams(DbParameters)` preservano valore
  e metadata (size, DbType, direction). Il parametro locale di ricerca
  continua a essere aggiunto per ultimo. Non cambia la composizione SQL.
- `DbLookUpTextBoxN`: già copia i valori con
  `SqlMapper.IParameterLookup`; nessun intervento.
- `NavFilterSqlEngine`: test di caratterizzazione: valori con
  apostrofo restano parametri, non vengono concatenati nello SQL.
- `QueryBuilderControl`: test di caratterizzazione: valori con
  apostrofo restano parametri.

## Questioni individuate — NON modificate per prevenire regressioni

1. `QueryBuilderControl.ComposeSqlQuery`: aggiunge `WHERE`/`AND`
   alla fine della stringa SQL. Valutare separatamente query con
   `ORDER BY`, `GROUP BY`, `UNION`, CTE e subquery prima di
   proporre un parser SQL o una policy di compatibilità. Non modificare
   ora le query prodotte.
2. `QueryBuilderControl.BuildSqlForRule`: in caso di colonna
   sconosciuta restituisce stringa vuota; analizzare la policy fail-closed
   quando si importano filtri, evitando una modifica improvvisa delle
   interrogazioni esistenti.
3. `QBEForm<ModelClass>.Repository`: getter privato convertiva
   `IPasseroRepository<ModelClass>` in `Repository<ModelClass>` (Dapper),
   ottenendo null con `EfRepository<ModelClass>` o un repository custom.
   **Corretto in fase 22.1** restituendo direttamente `mRepository`,
   senza cambiare la firma privata/pubblica, l'inizializzazione del
   repository o la connessione. Test dedicato con un'implementazione
   non Dapper dell'interfaccia. Questo corregge il getter, non certifica
   tutte le query EF di QBEForm: le prove SQL LIVE restano escluse.
4. `DbLookUpTextBox`: `ClearControls` istanzia controlli
   temporanei senza Dispose e intercetta eccezioni senza segnalarle;
   `LookUp`/sorgenti dinamiche possono conservare dati non validi
   dopo errori. Evitare refactor in questa PR.
5. `DbLookUpTextBoxN`: implementazione distinta; evitare di unificare
   il comportamento dei due controlli senza matrice di compatibilità.
6. `CameraForm`, `VideoImageAcquireForm`, `Layout`,
   `ModelComponent`, `GDGTextBox`, `TextBoxFramed`:
   richiedono uno specifico ciclo di test con Wisej browser e/o
   hardware; nessuna modifica non verificata.

## Criteri di accettazione

- Nessuna nuova firma pubblica né rimozione di metodi/eventi.
- Test testuali/parametrici nuovi e precedente suite xUnit completi.
- Build `PasseroDemo.Application` net48/net8/net9/net10.
- Solo Windows self-hosted, un job; nessuna pubblicazione o merge.
- Non dichiarare coperti i test browser/hardware/SQL LIVE.

## Validazione effettiva — PASS

- Commit di codice verificato: `cd0964f860f28788ea2a9b36d59de25b234e5191`.
- [GitHub Actions #42354242195](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42354242195):
  **SUCCESS**, **189/189 xUnit PASS**, build `PasseroDemo.Application`
  **4/4 PASS**: `net48`, `net8.0`, `net9.0`, `net10.0`.
- Il gate Fase 21 [#42354242126](https://github.com/gdelgiovine/PasseroFramework.Dev/actions/runs/42354242126)
  è stato avviato in aggiunta a causa del trigger sui test del progetto
  condiviso ed è terminato SUCCESS. La guardia correttiva nello stesso
  branch impedisce la ripetizione di quel job per questa PR.
- Solo Windows self-hosted, nessun hosted, nessun SQL/hardware LIVE.
- Nessun merge in `master` e nessuna modifica ai generatori.

## Fase 22.1 — Revisione statica ampliata e controlli pendenti

La seguente analisi è sul codice sorgente nel ramo PR #16. Le anomalie
non corredate di test eseguibili restano **solo osservazioni**, senza
modifiche di comportamento:

- **GDGTextBox / priorità alta.** Le opzioni
  `EnableVisibilityCheck` e `EnableEditabilityCheck` richiamano
  `ApplySecurityRules`, il cui corpo contiene soltanto codice
  commentato. Queste proprietà **non impongono alcun ACL**. Non
  adottarle come enforcement; utilizzare la sicurezza del Repository
  e le policy applicative già presenti. L'eventuale integrazione
  UI deve passare per un provider genericamente configurabile e test
  su sessioni diverse, non per liste hardcoded per View.
- **VideoImageAcquireForm / priorità alta.** `DownloadFileFromWeb`
  accetta URL non vincolati a HTTP(S), effettua `WebRequest.GetResponse`
  e una seconda richiesta con `WebClient.DownloadFile`, non rilascia
  esplicitamente la prima risposta e non applica limiti chiari per
  contenuto/timeout/dimensioni/redirezioni. Se URL configurabili da
  utenti meno fidati raggiungono questa funzione, valutare SSRF e
  consumo di risorse server. Il rilevamento video controlla
  `mFile_ContentType` anziché `mWeb_ContentType`: possibile
  classificazione errata della risorsa scaricata. Correggere con test
  di rete/infrastruttura isolati e specifica di URL consentite.
- **CameraForm / priorità media.** Il codice invoca
  `FileName.Replace(ext, ".jpg")` e `FileName.Replace(ext, ".webm")`
  senza assegnare il risultato; l'estensione non viene sostituita.
  Esistono chiamate asincrone a camera e Stream temporanei da
  testare con la camera Wisej 4.1 in un browser reale.
- **QueryBuilderControl / priorità alta.** `ComposeSqlQuery`
  concatena `WHERE` o `AND` alla fine del testo SQL. In presenza
  di `ORDER BY`, `GROUP BY`, `UNION` o SQL complesso, la
  composizione può produrre SQL sintatticamente errato. La policy
  per colonne sconosciute attualmente le omette; verificare
  se filtri salvati errati debbano fallire esplicitamente prima
  di cambiare il comportamento esistente.
- **QBEForm / priorità media.** Verificare la costruzione
  delle query per QueryGrid vs QueryBuilder, i parametri base,
  gli alias e i dialetti SQL. Il fix del getter repository
  non implica una certificazione SQL/EF completa.
- **TextBoxFramed / priorità media.** La misura del testo e il
  disegno delle linee dipendono da System.Drawing/Wisej; testare
  differenze di font e dimensionamento con un browser.
- **Layout / priorità bassa.** Il cambio `LayoutType` modifica
  `Dock` in modo non simmetrico tra le due modalità. Verificare
  visualmente resize e cambio layout prima di intervenire.
- **ModelComponent / priorità bassa.** Wrapper minimale
  `Component`/DataSource; non è emersa una correzione necessaria
  dal codice letto.

### Confini della correzione 22.1

Solo il getter privato di QBEForm è modificato, più un test che
simula un `IPasseroRepository<Author>` non Dapper. I contratti
pubblici rimangono invariati. Non vengono toccati code path hardware,
download web, SQL complesso o gestione delle autorizzazioni.
