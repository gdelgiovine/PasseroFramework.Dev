# Fase 27 — QueryBuilder e DbLookUpTextBox: robustezza

Baseline master `612404ca35190ee157fab362005f8bf37f823e66` (PR #16).
Branch indipendente dalle PR #17/#18/#19. Wisej.NET 4.1.7 e cinque TFM
net48/net481/net8.0/net9.0/net10.0. Nessuna nuova API pubblica o dipendenza.

## QueryBuilder

- Validazione dell'intero albero prima dell'import di regole/JSON e della
  generazione SQL: campo presente e univoco nel catalogo corrente, operatore
  implementato e consentito dalla colonna, tipo dichiarato coerente,
  condizioni AND/OR e struttura gruppo/regola non contraddittoria.
- JSON non vuoto deve contenere un array rules. Un array vuoto esplicito
  conserva il comportamento di nessun filtro. Campo/operatore sconosciuto
  non viene sostituito con la prima opzione del designer, né ignorato.
  Operatore omesso mantiene il default equal.
- Import non valido: InvalidOperationException (JsonException per sintassi
  JSON malformata), precedente albero non sostituito in caso di errore di
  validazione; SQLQuery e Parameters generati vengono invalidati. Il dialog
  standard segnala l'errore e viene rilasciato.
- SetColumns valida il nuovo catalogo contro le regole esistenti, preserva
  operatori/valori ricostruendo l'editor, non elimina implicitamente filtri
  riferiti a colonne rimosse. Per sostituire intenzionalmente la selezione
  usare ClearRules prima di SetColumns; LoadColumnsAndRulesFromQBE continua
  invece a sostituire insieme catalogo e regole come da contratto.
- Pubblicazione SQL e parametri solo dopo validazione/composizione riuscita.
  I parametri base sono invariati; nessun nuovo operatore, funzione,
  dialetto, UNION o aggregazione generati. QueryBuilderSqlComposer invariato.
- Dispose degli editor sostituiti e sospensione delle notifiche durante
  il caricamento del nuovo albero.

L'import inverso da SQL (ParseSqlToRuleSet/ExtractWhereClause) rimane un
percorso storico best effort, distinto dal formato di regole JSON. Non
è stata estesa o certificata la sua capacità di ricostruire SQL arbitrario;
base SQL con UNION/GROUP BY/HAVING mantiene la semantica F22. Il limite
del parser inverso non va confuso con la validazione delle regole salvate.
Non usare il filtro UI come confine di autorizzazione.

## DbLookUpTextBox (non DbLookUpTextBoxN)

- Reset Model, Value e ValidLookUp prima di ogni tentativo, in caso di
  null/clear e al cambio della sorgente o del filtro. Il cambio di
  configurazione non esegue automaticamente una query.
- Controlli temporanei per i valori di default rilasciati con using;
  un reset fallito non interrompe la pulizia delle altre associazioni.
  Diagnostica TraceWarning con solo tipo eccezione, senza dati o SQL.
- Risoluzione condivisa delle sorgenti statiche/dinamiche: rifiuto
  ExecutionResult falliti anche quando portano righe, lettura della
  proprietà Value (prima cercata erroneamente come campo) per
  ExecutionResult<T>. Predicato automatico locale al risultato, precedenza
  al SetFilter esplicito. Eliminata la conversione DataTable non utilizzata
  all'assegnazione della sorgente.
- Valore chiave assegnato alla proprietà Value utilizzato nella risoluzione
  del risultato generico anche in modalità enhanced; Value restituisce
  la chiave effettiva del record, non il testo del display. Risultato
  incompleto o errore di mapping: nessun successo parziale, reset di stato
  e dei controlli raggiungibili. Nessun replay durante eventi di binding.
- Contratto pubblico LookUp(bool)/eLookUp conservato; restituisce false in
  caso di errore/no match, notifica una volta al termine di un tentativo.
  Il precedente Lock viene ripristinato. ClearControls non cancella
  autonomamente il testo, salvo l'assegnazione di Value=null o un lookup
  fallito. Errori di reset non garantiscono la pulizia di una proprietà
  che rifiuta qualsiasi assegnazione; ValidLookUp rimane false.

Il ramo SQL del controllo legacy costruiva solamente la query e i parametri
senza eseguire una SELECT nel metodo LookUp. Non si introduce qui una nuova
esecuzione DB, politica di ownership della connessione o unificazione con
DbLookUpTextBoxN. Restano intatte le funzioni EnsureSQLQueryValueMember e
EnsureSQLQueryDisplayMember e le relative regressioni sui parametri.

## Gate

24 nuovi casi xUnit; totale atteso 271 sul branch indipendente.
Gate Controls richiede 24/24 casi mirati, suite offline completa e
build dei cinque TFM; SQL Server Pubs read-only solo se già autorizzato
e configurato. Gate integrato per regressione completa, runtime, publish,
binding CLR, API e package inspection. Solo Windows self-hosted.
Non sono ancora certificati browser/controlli Wisej realmente ospitati,
import SQL arbitrario, DBMS ulteriori o prestazioni.
Nessun merge, pubblicazione o intervento su FormGenerator e altre PR.
