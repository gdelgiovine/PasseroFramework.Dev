# Fase 26 — ReflectionHelper: cache e risoluzione degli overload

Baseline master `612404ca35190ee157fab362005f8bf37f823e66` (PR #16).
Estensione dell'audit F16, indipendente dalle PR #17 e #18.
Wisej.NET 4.1.7; net48, net481, net8.0, net9.0, net10.0.

## Implementazione

- Sostituzione delle cache statiche indicizzate da Type.FullName con
  ConditionalWeakTable<Type, ConcurrentDictionary<string, CachedMemberGroup>>.
  Il Type effettivo distingue anche assembly con stesso nome completo e
  AssemblyLoadContext differenti. I metadati associati alla chiave debole
  non mantengono da soli in vita un tipo scaricabile.
- Cache per nome, thread-safe, di soli metadati positivi. Nessun caching
  di istanze, argomenti, risultati, errori o nomi inesistenti. I parametri
  delle firme candidate vengono analizzati una volta per gruppo.
- Per gruppi omogenei di metodi pubblici di istanza non generici, scelta
  dell'unico overload con corrispondenza esatta dei tipi runtime degli
  argomenti. Per una singola firma semplice si ammettono anche riferimenti
  assegnabili senza conversione. Nessuna scelta basata sull'ordine o sulla
  sola arità delle firme.
- Getter/setter pubblici non indicizzati: percorso rapido se la firma
  corrisponde. Accessori non pubblici, membri statici, campi, proprietà
  indicizzate, nomi con varianti di maiuscole, shadowing/inheritance ambiguo,
  generic inference, conversioni, Nothing, Missing, optional, params,
  ByRef e dispatch dinamico/COM: binder Visual Basic originale.
- Scelta del binder prima dell'invocazione. Non esiste un percorso di
  retry dopo l'inizio dell'esecuzione. TargetInvocationException del
  percorso reflection conserva l'InnerException e il suo stack, come F16.
  Le eccezioni del binder legacy seguono il suo contratto.
- Firme pubbliche di ReflectionHelper invariate; CallByNameNC e CallByNameVB
  rimangono i riferimenti di compatibilità. Nessun intervento sulle altre
  funzioni reflection, sul repository, sui controlli o sul FormGenerator.

## Collaudi previsti

15 nuovi casi xUnit (262 attesi complessivi sul branch indipendente);
i 4 test originali F16 restano attivi. Il gate F16 richiede almeno 19
test mirati passati e build net48. Il gate integrato verifica suite
completa, runtime/build/publish e contenuto dei 4 pacchetti sui cinque TFM.

Casi: exact overload, alternanza a stessa arità, confronto con binder VB
per conversioni/optional/params/null/ByRef/indexer/generici/ereditarietà,
ambiguità, assenza di retry, collisioni di Type.FullName e assembly display
name, concurrent dispatch, cache negativa, Reflection.Emit RunAndCollect,
AssemblyLoadContext collectible con la stessa assembly identity.

Tutti i workflow restano su Windows self-hosted, senza SQL LIVE o
pubblicazione NuGet. I test di caricamento scaricabile usano net8.

## Limiti

La scelta conservativa mantiene il binder VB per i casi non dimostrati
sicuri, non pretende di reimplementare l'intero late binding VB.
Rispetto al vecchio codice possono cambiare risultati errati dovuti a
overload scelti per arità o a setter con argomenti ignorati; i casi
non semplici seguono ora esplicitamente il binder legacy.
Nessuna dichiarazione di speedup quantitativo: benchmark, workload
Wisej reale e profili di memoria di lunga durata restano F29/F31.
Non dichiarare superati i test fino alla lettura dei log del commit.
