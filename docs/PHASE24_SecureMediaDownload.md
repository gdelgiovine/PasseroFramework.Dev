# Fase 24 — VideoImageAcquireForm: sicurezza download remoto

Baseline: master `612404ca35190ee157fab362005f8bf37f823e66` (PR #16).
Wisej.NET 4.1.7; net48, net481, net8.0, net9.0, net10.0.
Perimetro: acquisizione Web; nessuna modifica a CameraForm, upload locale,
FormGenerator, autenticazione, repository o API pubbliche.

## Policy e compatibilità

- Solo HTTP/HTTPS, porte di default 80/443, URL assoluti fino a 4096 caratteri.
  Niente userinfo, host locali, proxy, cookie, credenziali o redirect automatici.
- Risoluzione DNS per ogni hop; rifiuto dell'intera risposta DNS se contiene
  almeno un indirizzo non pubblico, speciale o assegnato a un'interfaccia locale.
  I literal IPv4/IPv6 sono soggetti alla stessa policy.
- Il socket moderno si connette all'IP validato (ConnectCallback).
  Su .NET Framework, URI numerico e Host originale mantengono separati il
  ServicePoint e l'identità HTTP/TLS. Nessun callback accetta certificati
  con errori di validazione. Riferimento: Microsoft Reference Source,
  HttpWebRequest.GetRemoteResourceUri, _Connection.TlsStream e HttpClientHandler.
- Tre redirect al massimo, ciascuno rivalidato; nessun downgrade HTTPS -> HTTP.
- Configurazione applicativa opzionale: variabile d'ambiente
  `PASSERO_MEDIA_DOWNLOAD_ALLOWED_HOSTS`, lista di host esatti separati da
  virgola o punto e virgola, senza wildcard. Se impostata, vale anche per
  ogni destinazione di redirect. Se assente, si applica la policy IP pubblici.
  Configurazione riservata all'amministratore, non all'utente della form.
- Una singola acquisizione per risposta HTTP, senza il precedente secondo
  download. Deadline complessiva 30 s; limite 64 MiB applicato anche senza
  Content-Length, senza decompressione automatica. HTTP 200 completo richiesto.
- MIME ammessi: JPEG, PNG, GIF, BMP, WebP; MP4, WebM, QuickTime.
  Il formato deve essere consentito da ObjectTypeToAcquire e coerente con
  la firma iniziale dei byte. HTML, SVG e altri formati non ammessi.
  L'estensione deriva esclusivamente dal MIME verificato; FileName restituisce
  un nome remoto sanificato, RealFileName usa un GUID.
- Streaming con buffer 80 KiB; staging nella directory temporanea del processo
  e copia verso il percorso applicativo solo dopo i controlli.
  Pulizia best effort di staging/fallimenti, sostituzione, annullamento e chiusura.
  Il file selezionato e accettato è restituito al caller (ownership invariata).
- La preview Web usa il percorso relativo locale ImageSource/SourceURL e
  non decodifica l'immagine remota sul server. L'acquisizione video usa i
  metadati della risposta Web, non quelli del precedente upload.

## Verifiche previste

Suite xUnit offline: policy URI/IP, DNS misto, redirect e ripinning,
singola richiesta, MIME/firma, dimensione con/senza Content-Length,
risposta troncata, timeout, disposal e cleanup. Il trasporto HTTP effettivo
è provato in loopback sui cinque TFM tramite un probe che collega lo stesso
sorgente del trasporto: verifica IP vincolato, Host originale, path,
assenza di credenziali e redirect non seguito. L'uso del loopback è
riservato al probe interno, mai permesso dal percorso DownloadAsync.
Nessun servizio pubblico, database o configurazione di rete coinvolti.

Gate integrato Windows self-hosted: regressioni xUnit, probe trasporto,
cinque build/runtime/publish, binding CLR, API e package inspection.
Non si usa un runner hosted e non si pubblicano pacchetti.

## Limiti e condizioni di release

La policy restringe intenzionalmente destinazioni, porte, formati e
dimensioni rispetto al download legacy. Non è un decoder multimediale
completo né un antivirus: una firma iniziale non garantisce validità o
innocuità dell'intero file. Il percorso temporaneo applicativo deve essere
configurato per file statici, MIME corretti, senza esecuzione script,
con ACL e retention adeguate. GUID non è un sostituto dell'autorizzazione.
In produzione usare anche allowlist esplicita e firewall egress; IP
pubblici instradati internamente/NAT e policy di rete specifiche non sono
riconoscibili in generale dal solo client. Nessuna garanzia di cancellazione
dopo arresto anomalo del processo.

Il contratto sincrono dell'evento esistente rimane, con durata limitata
della richiesta. Non certificati ancora: sessione Wisej/browser e preview
reali, TLS end-to-end/SNI su tutti i runtime, compatibilità dei server CDN,
carichi concorrenti e sicurezza della configurazione del web server.
I risultati CI devono essere letti sul commit effettivo prima del merge.
