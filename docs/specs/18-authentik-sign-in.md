# 18 — Authentik sign-in for the Nala app

Status: in progress (MCP issuer migration)

Baseline: `master` at [a3f9965](https://github.com/gjdass/nala/commit/a3f9965f6b10023dff9f592752f139e0fd2165b2)

## Goal

Let existing Nala caregivers sign in through Gustave’s Authentik service on OpenMediaVault. Each caregiver must reach the same Nala account, with its existing ID, permissions, family memberships, and attribution of historical and queued entries.

This extends [02 — Authentication](02-auth.md) and relies on [03 — Family & baby profile](03-family-baby.md) and [04 — App layout](04-app-layout.md). [17 — Authentication modernization and read-only MCP](17-auth-mcp.md) governs delegated access.

## Current behavior

- Angular and the API share an origin through nginx. Angular initializes identity through `GET /api/auth/state`. ASP.NET Core uses a protected `nala.session` cookie carrying a Nala user ID and session ID. Each authenticated request validates its PostgreSQL session and loads the current user. The rolling idle timeout is 90 days. The production cookie is Secure, HttpOnly and SameSite=Strict. Setup, password login, invitation registration and completed password reset all use the Nala sign-in path. [AuthEndpoints.cs](https://github.com/gjdass/nala/blob/a3f9965/api/Nala.Api/Auth/AuthEndpoints.cs) · [Angular auth service](https://github.com/gjdass/nala/blob/a3f9965/web/src/app/core/auth/auth.service.ts)
- `FamilyAccess` resolves current membership using the existing Nala user ID. An instance admin without membership has no family access. Unknown and inaccessible babies both return 404. The service worker caches the shell and the offline queue replays under the original Nala account. [FamilyAccess.cs](https://github.com/gjdass/nala/blob/a3f9965/api/Nala.Core/Families/FamilyAccess.cs) · [Spec 04](https://github.com/gjdass/nala/blob/a3f9965/docs/specs/04-app-layout.md)
- Nala runs a separate OpenIddict issuer for MCP. ChatGPT and Claude discover Nala’s OAuth endpoints and use the approved client identities and callbacks, S256 PKCE, and caregiver consent per family. An MCP read requires a resource-specific access token, scope, an active grant and current domain access. The consent review and approval paths currently require a local password hash and bind approval to a password-derived credential stamp and the current Nala session. The PWA excludes MCP authorization and consent navigation from shell fallback. [McpOAuth.cs](https://github.com/gjdass/nala/blob/a3f9965/api/Nala.Api/Integrations/McpOAuth.cs) · [IntegrationEndpoints.cs](https://github.com/gjdass/nala/blob/a3f9965/api/Nala.Api/Integrations/IntegrationEndpoints.cs) · [PWA configuration](https://github.com/gjdass/nala/blob/a3f9965/web/ngsw-config.json)

## Decisions

### Provider identity and Nala session

- Use an ASP.NET Core OIDC handler with a dedicated confidential Authentik client and Authorization Code with S256 PKCE. The app uses top-level navigation to a same-origin Nala start endpoint. The API handles the callback and code exchange. Validate signature via trusted discovery and signing keys, exact issuer, audience and authorized party where applicable, token lifetime, state, correlation and nonce. Use HTTPS and explicitly registered callback URLs. Keep the app’s default authentication and challenge behavior for REST, including 401 for a missing session.
- After resolving an active local user via the external identity link, issue a fresh ordinary Nala session through the existing sign-in path. Keep upstream tokens out of the session cookie, Angular, browser storage and service-worker cache. Request `openid` and add profile scopes only if needed. The app sign-in client requires no upstream refresh token. Its access tokens confer no Nala REST or MCP access.
- Use Authentik’s per-provider issuer and a subject mode based on a stable internal identifier. Treat the hostname, application slug, issuer mode and subject configuration as identity infrastructure. A change requires a planned, verified relink. Preserve the literal validated pair, including issuer path and trailing slash.
- Authentik policy may restrict who can start SSO. Nala decides current instance role, family role, membership, active family, baby access and entry ownership. Authentik groups, email or profile changes never update those fields. [Authentik OAuth/OIDC provider](https://docs.goauthentik.io/add-secure-apps/providers/oauth2/)

### Required linking for existing users

1. **Operator preparation.** Inventory active Nala accounts through authorized instance administration and confirm which caregiver controls each Authentik account. Use email only to help users recognize accounts. Track completion by local account ID.
2. **First use.** In Settings, the caregiver signs in to their existing Nala account using the local password, re-enters that password, and chooses **Link Authentik account**. Require antiforgery protection and a short-lived, one-time link transaction bound to the exact Nala user, currently valid session, OIDC state and browser. Use a top-level Authentik sign-in with fresh authentication for link/relink. After callback, return to a same-origin review showing the local account and a recognizable Authentik account label. Require an explicit antiforgery-protected confirmation from the originating, still-valid local session. Discard the transaction on expiry, cancellation, session change or failed validation.
3. **Bind atomically.** Insert the exact verified `(issuer, subject)` against the existing Nala user ID. Enforce database uniqueness on the pair and on each user’s active link in this rollout. Rechecking account and session validity and consuming the link transaction must be race-safe. Repeating a confirmed link for the same pair and user is harmless. A different subject for an already-linked user or a subject linked to another user fails without overwriting or merging. Use generic user-facing errors that reveal no other account.
4. **Subsequent use.** After **Sign in with Authentik**, an active linked pair starts a Nala session for its existing user, even if the upstream email changed. An unmatched, revoked or deleted account receives a generic recovery screen and no Nala session. Offer the local sign-in and linking route while migration is open. A normal SSO callback cannot create an account, accept an invitation, replace a link or grant family membership. Initial setup, invitation registration and existing-account invitation acceptance follow spec 02. A new invited caregiver can link after obtaining a Nala account through that flow.
5. **Recovery and relink.** Use existing local password recovery when the caregiver still controls their account, with independently verified operator assistance if needed. A password reset alone never binds or unbinds an Authentik account. Treat relinking as a privileged, audited operation. The instance admin verifies the caregiver through a trusted channel, initiates a single-user recovery, and the caregiver proves control of the existing Nala account and the replacement Authentik account through the same fresh linking flow. Suspend the old link and revoke that user’s sessions, then install the replacement atomically after proof. Keep account ID, roles, memberships and data. Account deletion deactivates its link and leaves no sign-in route back to the deleted account. Reserve retired pairs against reassignment during migration. Treat suspected account takeover as an incident and revoke that caregiver’s MCP grants through Nala’s existing revocation path.

### Browser and iPhone PWA

- Preserve the established cookie and server-side session policy in the pilot. Use short-lived OIDC middleware correlation and nonce cookies with the minimum cross-site exceptions required by the chosen callback mode (Secure and HttpOnly). Keep `nala.session` Strict. A cross-site callback can arrive without that cookie. Resume linking from a same-origin review that rechecks the original session, and verify a following same-origin auth-state load before showing signed-in content. Use app-owned routes or allowlisted same-origin destinations and keep sensitive callback URLs out of history and logs as far as the protocol and browser allow.
- Serve start, callback, review data, and logout exchanges from the network. Exclude relevant top-level routes from the Angular shell navigation fallback and cache only the intended public shell and assets. Send `Cache-Control: no-store` on auth responses, and ensure reverse-proxy routing and logs cover these new paths.
- Local **Sign out** uses an antiforgery-protected POST, revokes the current Nala server session, clears its cookie and removes family data from the active UI. Never report server logout as complete if offline. Lock the local UI pending retry and require a resolved account state before resuming queued work. Revalidate after foregrounding or another tab’s logout. Keep unsent mutations bound to the original Nala ID and existing queue policy, and block cross-account replay. Present a signed-out screen without automatically starting Authentik again. A surviving Authentik SSO session can sign the same user back in after an explicit click.
- Sign-out is local to Nala. Upstream logout or deactivation leaves issued Nala sessions active under the local session policy. Nala provides incident revocation.
- If Authentik navigation returns in a different browser context, retry from the installed app or use password sign-in in Safari. Keep tokens and session cookies in their original browser context.

### MCP migration after app sign-in

**Target architecture.** Migrate the MCP OAuth issuer from Nala’s OpenIddict to Authentik, using a dedicated provider for ChatGPT and Claude. Authentik would own code exchange, access and refresh token issuance, and provider-side revocation. Nala would still serve `/api/mcp`, publish protected-resource metadata pointing to the Authentik issuer, validate MCP access tokens and enforce Nala consent and family access.

**Compatibility finding (2026-12-08).** Authentik 2026.11.0 was the latest stable release checked. Its OAuth authorization and token handlers do not bind access tokens to the requested RFC 8707 resource. The application ID token's audience is the OAuth client ID. Both RFC 8707 resource binding and Enterprise-labelled public MCP client metadata are open upstream with a 2027.2.0 milestone. Dynamic client registration is available in the open-source edition since 2026.8 and Authentik documents a bearer token and scope policy for registration. [Authentik 2026.11.0](https://github.com/goauthentik/authentik/releases/tag/version/2026.11.0) · [Resource binding](https://github.com/goauthentik/authentik/issues/27645) · [Public MCP clients](https://github.com/goauthentik/authentik/issues/27564) · [Authentik 2026.8](https://docs.goauthentik.io/releases/2026.8) · [Dynamic registration](https://docs.goauthentik.io/add-secure-apps/providers/oauth2/dynamic-client-registration/)

ChatGPT and Claude document predefined OAuth clients, CIMD and dynamic registration. ChatGPT requires its resource on authorization and token requests and S256 PKCE. Claude documents per-connector client credentials and shows the callback when custom credentials are configured. Prefer exact pre-registration if both connector surfaces support it in the pilot. Live connector negotiation and the deployed Authentik edition remain unverified. RFC 8707 resource binding is a release gate even for predefined clients, so Nala continues to issue MCP tokens with OpenIddict. Direct Authentik issuance, live connector cutover, and retirement of legacy issuance are deferred. [ChatGPT OAuth](https://developers.openai.com/plugins/build/auth) · [Claude custom connectors](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp) · [MCP authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)

**Authorization contract.** Validate the token signature or authoritative introspection result, exact issuer, validity, dedicated MCP resource audience, read scope and approved OAuth client binding. Reject browser tokens, other API audiences and unlinked subjects. Resolve a verified MCP issuer/subject to the same existing Nala user ID. If the dedicated provider emits a different pair, explicitly link it with fresh proofs using the same uniqueness and recovery rules. Check current family membership and an active caregiver-approved grant on each read. Provider OAuth consent establishes the client and scopes. The caregiver separately approves the named client and family in Nala, through signed-in Integrations settings or a verified continuation, with an explicit account and family review and CSRF protection. Preserve Settings grant management.

**Revocation.** Bind Nala consent to the verified connector authorization instance. Deleting a grant immediately denies reads, including with already-issued access tokens. The provider must support refresh revocation. Re-approval creates a new grant and cannot revive old credentials. Keep the existing issuer if Authentik cannot support these rules.

**Cutover.** Switch protected-resource metadata and token validation together. Caregivers reconnect and explicitly consent for each family. Keep the legacy issuer keys and grants available for rollback. In Authentik mode, accept Authentik MCP tokens only. If rolling back, restore discovery and validation together, retaining revocations from either mode. Retire the old issuance paths and their credential-stamp dependency after the rollback window.

**Fallback if a gate fails.** Nala continues to issue MCP tokens with OpenIddict. [Current MCP contract](17-auth-mcp.md)

## Data and deployment

- Add an identity-link table referencing the existing user, with issuer, subject, created time, and link state or retirement time. Keep link intent short-lived and single-use, with server-held state or a protected ticket backed by atomic consumption. Audit link, recovery, conflict and revocation with local IDs, actor, time and outcome. Restrict access to link records and avoid logging provider identifiers where local IDs suffice.
- Ship an additive PostgreSQL migration and an Authentik feature flag off by default. Keep Nala passwords and hashes, reset routes, account management, MCP grant data and the `nala-keys` volume during adoption. Keep `NALA_PUBLIC_URL` and the established MCP issuer origin stable. Retaining local passwords also preserves password-confirmed actions such as account deletion. Closing password entry points is a later decision requiring a recovery, account lifecycle and MCP consent review.
- Configure the canonical HTTPS issuer and dedicated clients for test and production. Pass secrets to the API through protected operator configuration. Keep credentials, cookies, OAuth data and family data out of logs. Both caregiver devices and the API reach Authentik over trusted TLS.
- Disabling Authentik blocks OIDC starts and callbacks and clears pending link state. Confirmed links, password hashes and existing Nala sessions are preserved. Keep issuer keys and MCP grants intact except for explicit incident revocations. See the [README](../../README.md#authentik-sign-in-pilot) for operator instructions.

## User stories

- As an existing caregiver, I can prove control of both accounts once and then use Authentik to reach the same families and entries.
- As a caregiver on an iPhone, I can reopen the installed app after sign-in, recover after a failed redirect, and keep queued edits attached to my account.
- As instance admin, I can recover a caregiver’s mistaken or lost link without granting family access or changing account ownership.

## Build slices

1. [x] Add opt-in provider configuration, identity-link persistence and confirmed two-account linking.
2. [x] Add Authentik app sign-in with the existing Nala session.
3. [x] Add link recovery and revocation.
4. [ ] Migrate the MCP OAuth issuer from OpenIddict to Authentik. Follow the [migration contract](#mcp-migration-after-app-sign-in) and [cutover checks](#mcp-issuer-cutover).

Use [unit tests only](../../CLAUDE.md#implementation-verification) for the migration slice. Cover changes to token validation and grant rules using in-process fakes.

## Slice 2 implementation

With the pilot flag enabled, the app login page opens `GET /api/auth/authentik/sign-in` by top-level navigation. The separate `GET /api/auth/authentik/sign-in/callback` shares OIDC verification with the existing linking flow. It issues an ordinary session only for the exact active issuer and subject linked to an existing user. The browser returns to the login route and resolves its account from a same-origin auth-state request. Both routes are network-only and responses are marked `no-store`; the callback supplies no continuation URL or browser-readable provider credentials.

The pilot uses local sign-out. Pending offline logout locks this tab and requires a retry. Offline entry requests include their originating Nala account ID so the server rejects a replay if the browser's current session belongs to another account. Password login remains available, including on invitation and MCP consent continuation screens.

## Slice 3 recovery policy

An instance admin independently verifies a caregiver through a trusted channel before approving a replacement from **Settings → Instance → Accounts**. The admin confirms the action with their own Nala password. Approval retires the old pair, revokes the caregiver’s current Nala sessions, and opens a 30-minute window for the caregiver to sign in locally and complete the existing password and fresh Authentik proof and review. A successful replacement consumes the approval. Retired pairs stay reserved. Cancelling, expiry, or disabling the pilot closes the window and keeps local password access available. The admin can issue another approval after re-verifying the caregiver. The admin can revoke a compromised link separately, which also revokes existing Nala sessions and delegated MCP grants. Routine recovery retains MCP grants. Both actions preserve the caregiver’s account ID and family permissions.

The instance has one admin. The admin can revoke their own compromised link with their Nala password and continue through local password recovery. Authentik replacement for the sole admin stays gated on an independently verified recovery procedure.

The password-only deployment retains its existing offline logout behavior. When the Authentik pilot is on, a logout retry against another account’s browser session reports that the original session could not be ended. The tab stays locked until the user chooses to continue and the app reloads auth state. The retry leaves both sessions and queues alone.

## Release qualification

These checks are for the operator to confirm before MCP cutover. Agent implementation ends with unit tests. Any work on release qualification requires a separate explicit request from the user. [Shared release rules](../../CLAUDE.md#release-qualification)

### MCP issuer cutover

- [ ] Confirm the deployed Authentik release supports RFC 8707 resource binding and that ChatGPT and Claude can connect, read and refresh.
- [ ] Confirm that revoking a family grant ends access and refresh, and that reconnecting cannot revive an old grant.
- [ ] Approve cutover and rollback. Keep OpenIddict available during the rollback window. Update [Spec 17](17-auth-mcp.md) and the [README](../../README.md#chatgpt-and-claude-integrations) when the active issuer changes.
