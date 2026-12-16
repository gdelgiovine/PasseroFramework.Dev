# Phase 20 — JWT authentication on arbitrary Wisej.NET 4.1 URLs

**Date:** 6 November 2026
**Author:** Gabriele Del Giovine
**Copyright:** (c) Gabriele Del Giovine 2026

## Corrected requirement

A validated JWT must authenticate navigation to **any supported Wisej.NET
application URL**, not only the historical `/JWTAUTH` and `/MYCMD`
commands. Authentication is independent from URL routing. Deep links
continue to work, subject to Wisej's `Default.json` routing configuration
and any explicitly configured `allowedRoutes`.

**JWT delivery:** `Authorization: Bearer <token>` via HTTPS. A browser
cannot attach custom headers to a URL typed into its address bar.
Consequently, the client must first obtain an authentication cookie through
a secure HTTPS request (the bearer may be submitted to **any application
URL**, including a compatible bootstrap request). The same browser then
navigates to its requested Wisej URL. JWTs must not appear in the URL
query string, browser history, referrer, or logging.

## ASP.NET Core implementation — .NET 8, 9, 10

- The demo registers ASP.NET Core Cookie authentication even if OIDC
  providers are not configured.
- After `app.UseAuthentication()` and before `app.UseWisej()`,
  `JwtUrlAuthenticationMiddleware.HandleAsync()` checks **all incoming
  paths** for a bearer header. Without a bearer header it leaves normal
  cookie and login behavior intact.
- Bearer validation enforces issuer, audience, signature, lifetime,
  non-empty subject, algorithm and expiration. Invalid bearers fail with
  401 rather than silently authorizing via an unrelated cookie.
- Valid bearer on HTTPS yields a Data Protection protected, HttpOnly,
  Secure, SameSite=Lax cookie, expires no later than JWT expiration and
  at most 30 minutes from issuance. No raw bearer or application payload
  appears in ticket claims.
- The validated principal is assigned to the current HttpContext, the
  cookie is written to this client's response, and the **original path
  passes to Wisej unchanged**.
- `/JWTAUTH` and `/MYCMD` still return `OK` when the bearer exchange
  succeeds, solely as legacy aliases. They are not required by any
  other URL.
- Wisej `Program.Main` inspects the HTTP principal at **new-session
  startup** and automatically opens MainPage for a JWT principal tagged
  with a valid absolute expiration; otherwise the existing login
  page is displayed.
- The JWT expiry is copied (not the token itself) into this specific
  Wisej session. `AuthenticatedSecuritySession.Current` checks it on
  every principal lookup, including WebSocket execution, and refuses
  authorization after JWT expiry even if the Wisej session remains alive.
- The old pre-Wisej command handlers now fail closed rather than claiming
  that an authenticated Wisej session was created without a secure
  HTTP handoff.
- An old `CaptureToSession()` invocation at host startup was removed:
  `Application.Session` must only be accessed inside a Wisej session.

## Isolation and verification

A focused xUnit suite uses ASP.NET Core **TestServer**, with an HTTPS
request scheme and two separately managed client cookies. It checks
distinct URLs per user, isolation of ASP.NET Core authentication tickets,
subsequent URL navigation, rejection of invalid bearers and legacy aliases.
An independent negative test rejects bearer credentials on HTTP.
TestServer exercises the authentication middleware and protected cookies,
**not an actual TLS handshake** and not a real Wisej browser session.
A Kestrel TLS self-signed listener was attempted on the Windows self-hosted
runner, but its handshake failed with an unexpected EOF before entering
application code; do not claim TLS verification from that attempt.

## Important remaining limits

- The IIS/System.Web **net48** host does not execute ASP.NET Core Startup.cs.
  The portable JWT validator compiles on net48, but arbitrary-URL cookie
  authentication requires a separate System.Web module / FormsAuth
  integration and hosted validation. Do not claim the feature operates
  on net48 until implemented and proven.
- Application URLs not configured as Wisej routes remain unrecognized:
  middleware authentication does not alter `Default.json` routes.
- A true Wisej 4.1 server/browser test with WebSocket must confirm that
  the principal reaches `Program.Main`, session behavior across
  postbacks, expiry, navigation, logout and reconnect.
- For NLB/multi-node deployments, ASP.NET Core Data Protection key
  material must be shared securely and cookie domain, TLS and affinity
  policies must be reviewed.
- A local logout must also revoke the ASP.NET Core cookie, not simply
  clear Wisej session keys. End-to-end logout remains a release gate.
- Application-level authorization must still validate every resource;
  receiving a cookie does not authorize arbitrary business operations.

## Governance

This is a stacked Draft branch on Phase 19 (PR #13); Phase 19 is stacked
on PR #12. Neither parent branch nor `master` is changed. No
FormGenerator, SQL LIVE, GitHub-hosted runners, external NuGet publishing,
nor automatic merging.

Sources:
- https://docs.wisej.com/docs/controls/general/application/
- https://docs.wisej.com/docs/concepts/configuration/
- https://docs.wisej.com/docs/concepts/security/
- https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication
