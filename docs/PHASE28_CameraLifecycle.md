# Fase 28 — CameraForm e risorse multimediali

Baseline master `612404ca35190ee157fab362005f8bf37f823e66` (PR #16).
Branch indipendente dalle PR #17/#18/#19/#20. Wisej.NET 4.1.7; cinque
TFM net48/net481/net8.0/net9.0/net10.0. Nessuna nuova API pubblica o
dipendenza, nessun intervento su FormGenerator.

## Lifecycle

- Una acquisizione per istanza della form: Idle, TakingPhoto, Recording,
  AwaitingUpload, SavingVideo, Completed, Closed. Transizioni serializzate;
  doppio click, doppio stop, upload inattesi/duplicati e pubblicazione dopo
  chiusura non possono completare una seconda acquisizione.
- GetImageAsync atteso anche in caso di errore; alla chiusura si sblocca
  l'attesa della form e si dispone l'eventuale immagine restituita in ritardo.
  Non è una cancellazione del dispositivo/browser: Wisej non espone un
  token di cancellazione su GetImageAsync. Il task interno può restare
  pendente se il browser non risponde.
- FormClosed ed Error collegati, Dispose diretto gestito; stop del timer,
  stop della registrazione se attiva, rilascio del controllo tramite il
  base Dispose. Nessun dato di acquisizione pubblicato prima del successo.
- Registrazione esplicita video/webm, updateInterval=0: upload unico al
  termine, non upload intermedi. Dopo StopRecording la form attende il
  risultato, senza spegnere subito la sorgente. Cancel resta accessibile.
- Durata in minuti 1–60 come nel designer originario; Stopwatch e confronto
  sulla durata totale (prima diff.Minutes non raggiungeva 60). Nessun
  ulteriore timeout artificiale per l'upload. La form può essere annullata.

## File e ownership

- Estensione realmente sostituita con jpg/webm; nomi foglia, niente path
  traversal, ADS, caratteri pericolosi o nomi device riservati Windows.
- Foto codificata esplicitamente JPEG, non soltanto rinominata.
- Video scritto in binario con buffer di 80 KiB; controllo MIME, lunghezza
  dichiarata e intestazione EBML con DocType WebM. Il JavaScript Wisej 4.1
  usa new Blob([event.data]) senza tipo: si ammette MIME generico o vuoto
  esclusivamente con intestazione WebM verificata. Lo stream di upload
  rimane di proprietà di Wisej; non viene chiuso dal controllo.
- Staging temporaneo nello stesso percorso applicativo, rename senza
  sovrascrittura; collisioni risolte con suffisso GUID. L'output effettivo
  viene restituito tramite RealFileName/FileName/ContentLenght. Pulizia
  best effort dei file incompleti o non consegnati al caller.
- CameraImage e file completato trasferiti al caller, come da contratto:
  il caller deve disporre l'immagine e gestire la retention del file.
  VideoImageAcquireForm ora propaga ApplicationTempPath, crea una preview
  detached, rilascia CameraImage e pulisce le proprie acquisizioni
  sostituite/annullate, conservando il risultato accettato. Intervento
  limitato al ramo Camera, non al download Web F24.

## Verifiche

45 nuovi casi xUnit offline (292 attesi complessivi sul branch indipendente).
Test di nome/estensione, GDI JPEG reale, WebM e lunghezze, stream non
seekable, interruzione, collisioni concorrenti, durata, transizioni,
annullamento, Dispose della form e conservazione della proprietà del file.
Gate F28 richiede esattamente 45/45 casi; gate integrato esistente verifica
la suite completa, cinque build/runtime/publish, binding e pacchetti.
Windows self-hosted soltanto. Nessun nuovo SQL LIVE o NuGet publish.

## Limiti

Il controllo EBML è una verifica del formato iniziale, non un decoder
video/antivirus. Rimangono da provare browser e dispositivi reali (permessi,
MediaRecorder, supporto WebM, errore/cancel durante upload, timing,
preview e rilascio delle tracce). La verifica non garantisce che una
registrazione di 60 minuti abbia dimensione compatibile con i limiti
Wisej/IIS/Kestrel: rispettare i limiti di upload, storage, ACL e retention
dell'applicazione. Non viene introdotto un nuovo limite fisso al peso
dei video; buffering del client e dello stack Wisej fuori dal controllo.
La directory applicativa temporanea deve essere priva di esecuzione script,
con autorizzazioni e regole statiche appropriate; i file .capture di
staging non devono essere serviti. Nessun cleanup garantito dopo crash del
processo. Nessun merge automatico; PR #17 e #21 toccano porzioni diverse
di VideoImageAcquireForm, da verificare insieme prima dell'integrazione.

Riferimenti API: https://docs.wisej.com/extensions/api/wisej.web.ext.camera/wisej.web.ext.camera.camera/
e sorgenti Wisej 4.1:
https://github.com/iceteagroup/wisej-extensions/blob/4.1/Wisej.Web.Ext.Camera/Platform/wisej.web.ext.Camera.js
