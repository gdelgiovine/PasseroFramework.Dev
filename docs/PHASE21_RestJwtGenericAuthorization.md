# Fase 21 — REST JWT stateless e autorizzazione generalizzabile

**Autore:** Gabriele Del Giovine — (c) Gabriele Del Giovine 2026
**Base:** master @ 403e16d9 (2026-11-06)
**Generatore di form:** escluso dalla revisione.

## Architettura confermata

L'host Wisej.NET ospita **due superfici separate**:

1. UI interattiva: Wisej, Application.Session, login locale / OIDC.
2. Funzioni HTTP REST: PreWisejCommandRouter, handlers e singole richieste
   autenticate via Authorization: Bearer. Nessun cookie, form, sessione
   Wisej, login automatico, callback globale di identità o URL obbligatorio.

Il router preesistente ora risolve la registrazione più specifica fra
percorsi annidati, per esempio `/services/orders/42` passa all'handler
`services/orders`; non richiede un prefisso `/api` o `/JWTAUTH`.

`JwtProtectedPreWisejCommandHandler` è un **decorator** applicabile a
qualsiasi `IJwtAuthenticatedApiHandler` e fa quanto segue:
- valida un JWT per ciascuna richiesta (firma, iss, aud, exp);
- non accetta cookie browser come autenticazione sostitutiva;
- fornisce `JwtAuthenticationResult.Principal` solo nell'argomento del metodo;
- evita `Application.Session` e qualsiasi stato globale per identità.
- un X-Payload-Token fornito ma invalido fallisce invece di essere ignorato.

Le chiamate applicative possono applicare ACL con
`ClaimsSecurityPrincipalProvider(() => identity.Principal)` e
`ModelAuthorizationPolicy`, senza dipendere da Wisej o da HTTP
nel motore di autorizzazione. Non interpretare claims provenienti da
un principal non verificato.

`/JWTAUTH` rimane endpoint diagnostico opzionale, senza login;
`/MYCMD` è il demo di una REST API protetta. Esempio aggiuntivo:
`/services/ping` illustra il routing senza prefisso fisso.

## Generalizzazione della sicurezza delle View

`ModelAuthorizationPolicy`: riusa la funzione esistente
`SecurityAuthorization.DemandRepositoryOperation`, incluse le scope
Model / Repository / ViewModel. Risolve il servizio corrente a ogni
operazione e nega in mancanza del servizio (fail closed).

`JsonSecurityServiceFactory`: centralizza composizione di
provider ACL e risoluzione percorsi dei file; riceve esplicitamente
l'identità **già autenticata** per `$currentUser`. Le API possono usare
il medesimo adapter ACL con un principal di richiesta JWT anziché con
`AuthenticatedSecuritySession`.

`ModelSecurityViewBinder`: traduce i permessi in flag di
`DataNavigator` e protezione dei binding dei controlli Wisej.
L'aspetto UI non sostituisce il controllo su repository.

`frmAuthors` ora descrive solo la configurazione del modello e
chiama un binder riutilizzabile, senza ricopiare controlli ACL e
mapping dei pulsanti per ogni schermata.

## .NET Framework 4.8 / ASP.NET Core

- ASP.NET Core: handler HTTP registrati **prima di UseWisej()**, pipeline
  OIDC/cookie interattiva non modificata rispetto al baseline F19.
- System.Web: pipeline `Global.asax` opt-in mediante
  `Passero.ApiEnabled=true` in AppSettings; chiavi
  `Jwt.SecretKey`, `Jwt.Issuer`, `Jwt.Audience` fornite
  esclusivamente dal configuration/secret store, mai committate.
- L'autenticazione REST avviene prima di Wisej su entrambi gli host e
  non richiede sessioni client.

## Gate e limiti

Test mirati: router annidato e boundaries, due client concorrenti,
assenza di cookie come autenticazione sostitutiva, JWT/payload non valido,
policy generiche e identità da claims. Build net48/net8/net9/net10.
Non dichiarare test HTTP end-to-end IIS o WebSocket eseguiti:
servono prove host reali separate. Il generatore di form è escluso.
Nessuna action GitHub-hosted, SQL LIVE o pubblicazione NuGet.
