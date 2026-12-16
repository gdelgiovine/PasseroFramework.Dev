# Fase 19 — Wisej.NET 4.1.x: isolamento delle sessioni e sicurezza

**Data:** 6 novembre 2026  
**Autore:** Gabriele Del Giovine  
**Copyright:** (c) Gabriele Del Giovine 2026

## Perimetro

Verifica successiva alla PR #12 (`audit/integration-f11-f16`),
senza riaprire i test già certificati. Il generatore di form rimane
escluso e Wisej.NET supportato è esclusivamente **4.1.x**.

## F19-01 — Evento barcode statico globale (rischio confermato e corretto)

Nella versione precedente `SerialBarcodeReaderHub.BarcodeScanned` e
`_exclusiveHandler` erano statici per processo. Una sessione A poteva
registrare un handler esclusivo al posto della sessione B, mentre
l'evento broadcast esponeva scansioni di A a tutti i listener.

Il nuovo hub conserva le firme pubbliche (`BarcodeScanned`,
`AcquireExclusive`, `ReleaseExclusive`, `RaiseBarcodeScanned`)
ma associa ogni operazione a `Wisej.Web.Application.Current`,
identità dell'istanza di sessione corrente. Non usa `ThreadStatic`,
`Thread.CurrentThread`, né un fallback globale in assenza di contesto
Wisej valido: **fail closed**.

Un `ConditionalWeakTable<object, BarcodeSessionListeners>` mantiene
separati gli handler; le istanze di sessione concluse non sono mantenute
vive dall'hub. Gli handler sono acquisiti sotto lock e invocati fuori
dal lock, consentendo la disiscrizione dalla callback.

**Nota:** il controllo `SerialBarcodeReader` espone anche un evento
**di istanza** `OnBarcodeScanned`. Tale evento era già locale al
controllo; non è stato collegato automaticamente al bus statico in
questa modifica, per non introdurre doppie notifiche nei consumer.

**API richiamate senza contesto Wisej**, ad esempio in una normale
Task.Run o in un thread arbitrario, ora devono ripristinare il
contesto corretto tramite `Application.Update`/`RunInContext`.
Il vecchio comportamento cross-session non è più supportato.

## F19-02 — Identità con risolutore globale

`AuthenticatedSecuritySession.CurrentIdentityResolver` rimane un
delegato statico. Nella demo l'unica assegnazione osservata è a
startup e usa `IHttpContextAccessor.HttpContext?.User`: il callback
non cattura un oggetto identità di singola sessione e risolve la
richiesta corrente. Si raccomanda di configurarlo **una sola volta**
a startup, senza cambiarlo in risposta a login/logout.

Le credenziali locali gestite tramite `SignIn`/`SignOut`
vengono conservate in `Wisej.Web.Application.Session` e quindi
restano session-scoped. La sicurezza di runtime OIDC richiede ancora
test HTTP/sessione reali. Nessuna modifica al flusso OIDC, per non
alterare un comportamento già verificato nei test offline.

## F19-03 — Pre-Wisej JWT (rischio operativo da certificare)

`JwtAuthPreWisejCommandHandler.TryHandle()` richiama
`JwtAuthHandler.TryAuthenticate()`. Quest'ultimo usa
`Wisej.Web.Application.Session` e il callback
`AuthenticatedSecuritySession.SignIn`, mentre il middleware di
command routing viene eseguito **prima di `app.UseWisej()`**
nella demo.

Wisej.NET 4.1 richiede un contesto della sessione valido per
`Application.Session`. È necessario testare una richiesta JWT valida
tramite la pipeline HTTP reale e verificare che la risposta non
autentichi una sessione diversa o preesistente. Se manca il contesto,
il flusso va riprogettato distinguendo:
- validazione del JWT nella richiesta HTTP pre-Wisej;
- associazione dell'identità alla sessione Wisej autenticata mediante
  handoff verificato, monouso e con expiration.

**Non** inserire un'identità globale di fallback, né scrivere una
sessione Wisej inesistente. Il flusso JWT rimane fuori dalla
certificazione end-to-end fino a questo test; la firma/validazione
del JWT non viene modificata con questa PR.

## Regressioni e confini

Sei test offline coprono due identità di sessione, handler
esclusivi indipendenti, disiscrizione, dispatch concorrenti,
mancanza di sessione e rimozione di handler durante callback.
Il test offline usa chiavi sessione simulate e verifica il router
condiviso dalla implementazione; **non equivale a un test reale nel
browser Wisej**.

Un unico job Windows self-hosted esegue test net8 e
compilazione Controls net48. Nessuna prova SQL LIVE,
nessun merge, nessuna azione sul generatore o sul branch master.

Riferimenti ufficiali Wisej.NET 4.1:
- https://docs.wisej.com/api/wisej.web/general/application/
- https://docs.wisej.com/docs/concepts/session-management/
