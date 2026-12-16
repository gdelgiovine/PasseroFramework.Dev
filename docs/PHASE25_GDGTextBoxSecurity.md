# Fase 25 — GDGTextBox e proiezione della sicurezza del modello

Baseline: master `612404ca35190ee157fab362005f8bf37f823e66`.
PR #17 (F24) indipendente, non incorporata in questo branch.
Target: net48/net481/net8.0/net9.0/net10.0; Wisej.NET 4.1.7.

## Contratto

Le vecchie proprietà EnableVisibilityCheck, EnableEditabilityCheck,
VisibilityAllowedUsers, EditabilityAllowedUsers e Business* sono
conservate; la loro implementazione precedente non applicava ACL.
Non si attiva implicitamente una policy basata sulle liste del designer.
Si aggiunge un unico metodo pubblico di opt-in:

```csharp
// Nel codice server della View, usando la stessa policy del ViewModel:
// prima di associare/esporre i dati al client.
txtName.BindSecurityPolicy(modelPolicy, nameof(MyModel.Name));

// Dopo un cambio di identità, policy, permessi o contesto:
txtName.ApplySecurityRules();
```

La policy è mantenuta per istanza del controllo, non in un resolver
globale. La property deve essere pubblica, di istanza, leggibile e non
indicizzata; il nome della risorsa è identico a ControlsUtilities:
SecurityAuthorization.GetResourceId(ModelType) + "." + Property.Name.
Configurare soltanto dal codice server attendibile.

- Visible = Model/Repository/ViewModel Read AND Property Read.
- ReadOnly = NOT (Read consentito AND setter pubblico AND
  (Model/Repository/ViewModel Insert OR Write) AND Property Write).
- Il servizio corrente viene risolto una volta per rivalutazione, senza
  cache dell'identità o delle decisioni. Le ACL e la deny precedence sono
  quelle esistenti, non nuove liste di autorizzazione.
- Provider mancante o errore di valutazione: invisibile e read-only.
  DisabledSecurityService conserva l'opt-out esplicito già esistente.
- Binding non valido: eccezione prima di sostituire la policy precedente.
- Nessun binding esplicito: comportamento storico, ApplySecurityRules no-op.
- I flag legacy non possono disabilitare una policy collegata, neppure
  se entrambi vengono impostati a false.

## Integrazione e limiti

Il binding è intenzionalmente esplicito. Non cambia la semantica dei
controlli esistenti, non migra automaticamente le liste legacy in ACL,
non modifica il binder generico F21 o il repository. Il controllo collegato
delega Visible e ReadOnly alla propria policy: non sovrascrivere tali
proprietà successivamente con un secondo binder o codice applicativo.
Se si usa ModelSecurityViewBinder per il resto della View, applicare la
policy specifica GDGTextBox dopo il binder generico; richiamarla quando
cambia il contesto. Nessun aggiornamento automatico a ogni postback,
nessuna garanzia di revoca di dati già inviati al browser.

È solo presentazione. ReadOnly/Visible non impediscono a un client
ostile di inviare richieste. I dati non autorizzati non devono essere
caricati/inviati al client; enforcement e validazione degli aggiornamenti
rimangono obbligatori nei servizi/repository. Non utilizzare le liste
legacy come ACL e non catturare identità di un utente in un resolver globale.

## Collaudo

23 nuovi casi xUnit: scope Read, Insert/Write, property, getter-only,
risorsa, servizio assente/errore/opt-out, rivalutazione, ACL reali con
due principal separati, deny, validazione della property, mapping del
controllo Wisej offline e compatibilità legacy. Totale atteso sul branch:
270 test (247 baseline + 23). I gate esistenti sono Windows self-hosted;
nessun SQL LIVE o pubblicazione pacchetti richiesti. Verificare i risultati
sul commit reale prima del merge. Due browser/sessioni Wisej realmente
ospitate e comportamento dopo postback restano prove della fase 29.

Esclusi: FormGenerator, PR #11, aggiornamenti NuGet, JWT e fase 24.
