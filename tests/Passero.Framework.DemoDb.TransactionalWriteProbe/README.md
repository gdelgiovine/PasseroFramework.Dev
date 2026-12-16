# Test temporaneo di scrittura con chiavi composte

La suite usa SQL Server `pubs` **soltanto come contesto di connessione**. Tutti gli INSERT/UPDATE/DELETE riguardano esclusivamente `#PasseroCompositeWriteProbe`, una **tabella temporanea locale** creata in `tempdb`, isolata per sessione e transazione.

- Dapper.Contrib: INSERT / UPDATE / DELETE su `(KeyA,KeyB)`.
- EF Core: INSERT / UPDATE / DELETE sullo stesso tipo in una nuova sessione.
- Ogni transazione viene annullata nel blocco `finally`; non viene mai chiamato `Commit`.
- Anche alla chiusura della connessione SQL Server elimina la tabella temporanea.
- Nessuna tabella applicativa o dato permanente di `pubs` viene modificato.
- Le eccezioni vengono riportate per classe e fase, evitando credenziali e dati del database.

Richiede un SQL Server raggiungibile e permessi standard di creazione delle tabelle temporanee in `tempdb`. Configurazione condivisa con il probe read-only: `PASSERO_DEMO_SQL_SERVER`, `PASSERO_DEMO_TRUST_SERVER_CERTIFICATE`, fallback `PASSERO_DEMO_DB_CONNECTION_STRING`.

## Casi anomali (eseguiti automaticamente nello stesso probe)

- **Dapper.Contrib**: la stessa coppia di chiavi provoca errore SQL 2627/2601; due coppie con la prima componente uguale e la seconda diversa sono consentite; i record rimangono invariati dopo l'errore.
- **EF Core**: il tentativo di INSERT con chiave duplicata genera `DbUpdateException` contenente la violazione di unicità SQL; la transazione rimane annullabile.
- **Concorrenza ottimistica EF Core**: un'entità con `[Timestamp]` legge una colonna SQL `rowversion`. Un UPDATE ADO.NET nella medesima transazione rende obsoleto il token; `SaveChanges` deve generare `DbUpdateConcurrencyException` senza sovrascrivere il valore più recente.
- **Rollback verificato**: dopo ogni test di anomalia viene controllata l'assenza della tabella temporanea con `OBJECT_ID`.

Il test del conflitto `rowversion` simula un aggiornamento concorrente; **non** dimostra la gestione di due transazioni simultanee su connessioni differenti, né certifica politiche di retry, isolamento, deadlock o timestamp di business.

**Limite operativo**: la suite non crea tabelle permanenti né modifica i dati `pubs`; utilizza soltanto tabelle temporanee di sessione in `tempdb`, annullate mediante rollback.

## Concorrenza effettiva — due connessioni SQL Server

Il probe esegue inoltre **sei verifiche** con due istanze `SqlConnection` indipendenti e sessioni SQL diverse (`@@SPID` confrontato):

1. EF Core legge `rowversion` nella transazione A; la transazione B aggiorna e conferma su un'altra connessione; `SaveChanges` sulla A rileva `DbUpdateConcurrencyException`.
2. Dopo il rollback della A, il valore confermato dalla B è ancora presente.
3. Dapper legge un token `rowversion` nella transazione A; dopo l'UPDATE confermato dalla B, una query `UPDATE ... WHERE Version=@expected` restituisce zero righe.
4. Dopo il rollback della A, il valore confermato dalla B rimane invariato.
5. Una transazione A mantiene un lock esclusivo sulla riga; una transazione B indipendente tenta l'UPDATE con `SET LOCK_TIMEOUT 600` e riceve l'errore SQL 1222.
6. Il rollback di entrambe le transazioni conserva il valore precedentemente confermato.

Il test usa esclusivamente **`##PasseroConcurrentProbe`, tabella temporanea globale di SQL Server in `tempdb`**. La connessione proprietaria resta aperta per l'intera prova; un lock applicativo esclusivo (`sp_getapplock`) impedisce conflitti con esecuzioni simultanee della stessa suite. Se la tabella esiste già, il test si interrompe senza toccarla. Il blocco `finally` elimina la tabella con `DROP TABLE` e rilascia il lock applicativo. Nessun oggetto permanente e nessun dato di `pubs` vengono modificati.

**Limiti**: il test verifica il conflitto EF Core e un UPDATE Dapper con token esplicito. `DapperDbContext.MarkModified` delega a Dapper.Contrib e **non implementa automaticamente** un confronto `rowversion`; non deve essere considerato concurrency-safe senza una condizione esplicita. La prova di timeout non è un deadlock SQL Server (errore 1205), e non certifica retry automatici.
