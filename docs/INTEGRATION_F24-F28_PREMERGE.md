# Integrazione F24–F28 — premerge

Baseline master: 612404ca35190ee157fab362005f8bf37f823e66 (PR #16).
Commit individuali collaudati:
- PR #17 / F24: 2b9a421de4c5a80f54e9b0784c0edb0c5b04f78e — 50 nuovi test.
- PR #18 / F25: 4b6094279410f81af42e952901e637ed7a46432f — 23 nuovi test.
- PR #19 / F26: e2496f7848069d41812e7d4c0d9fde6e35c5c3ca — 15 nuovi test.
- PR #20 / F27: ff17978963f01595d1f0bdf5a339d00acb28a591 — 24 nuovi test.
- PR #21 / F28: 4ff76403abc49047f9c5e9512392e18191d5ed62 — 45 nuovi test.

L'albero di integrazione mantiene tutti i blob originali non sovrapposti,
con merge a cinque parent per conservare i 50 commit individuali.
Unico sorgente condiviso dalle due PR: VideoImageAcquireForm.cs.
Risoluzione: percorso Web F24, percorso Camera F28, coordinamento di
ReleaseMediaCaptures richiamato sia da FormClosed sia da Dispose.
Cleanup idempotente; viene conservato soltanto il file accettato,
senza toccare file esterni al percorso di acquisizione. Il designer
chiama il cleanup prima del Dispose delle componenti.

Quattro nuovi casi offline di integrazione (nessuna selezione,
Web, Camera, file esterno): verificano cleanup e ownership della form
su Dispose ripetuto. Totale atteso: 247 + 157 + 4 = 408 test.
Il gate integrato controlla anche la presenza e l'esito di ciascuna
suite F24–F28 e della suite di ownership, oltre al totale.
Conservati probe trasporto HTTP loopback sui cinque TFM,
gate F16/F26 Reflection, F27 Controls SQL Server LIVE read-only se
configurato, F28 Camera, REST JWT, lifecycle e publish/API/package inspection.
Il gate NuGet viene riattivato per questo branch e richiede almeno
25 progetti SDK-style (nuovo transport probe compreso), senza
FormGenerator legacy. Audit feed mancante o incompleto è un errore.

Nessun aggiornamento NuGet o cambio target: net48/net481/net8/net9/net10,
Wisej.NET 4.1.7. Solo runner Windows self-hosted. Nessun publish NuGet,
nessuna modifica a master/PR originali/PR #11 prima dell'approvazione.
I risultati individuali non certificano la composizione: leggere
i log della PR integrata prima del merge. Browser, IIS reali,
TLS end-to-end, dispositivi, DBMS ulteriori e benchmark restano F29–F31.
