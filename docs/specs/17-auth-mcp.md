# 17 — Authentication modernization and read-only MCP

Status: in progress

The [compatibility trial results](17-compatibility-results.md) record the verified synthetic flows and surface availability.

## Goal

Let a caregiver connect ChatGPT or Claude to Nala to retrieve a baby's records and statistics. Each caregiver can see and revoke what they have authorized. The installed Nala app continues to use its existing browser session.

## Current architecture

- **Browser identity.** `Nala.Api` uses a protected `nala.session` cookie with a user ID and session ID. `SessionService` validates the PostgreSQL session and loads the current user on each authenticated request. The session expires after 90 days idle. Setup, login, invitation registration and completed password reset use the same sign-in path. See [02](02-auth.md).
- **Domain authorization.** `Nala.Core` uses `FamilyAccess` to check current membership. A baby belongs to one family. A user can belong to several. Inaccessible and unknown babies are indistinguishable, including for an instance admin. See [03](03-family-baby.md).
- **Browser behavior.** Angular resolves identity through `/api/auth/state`. The service worker caches the app shell. Offline mutations keep their original user ID and replay in order only under that account. History requires the network and `/api/live` is polled using the browser session. See [04](04-app-layout.md).
- **Read services.** Core provides baby discovery and cursor-paged lists for feed, sleep, diaper, pump, growth and health. `TrendService` provides sleep, feed, diaper, pump and growth trends. The PWA currently applies its history time filter while consuming pages. The MCP history contract needs a bounded query at the persistence boundary. See [11](11-history.md) and [12](12-trends.md).
- **Deployment.** Docker Compose runs nginx, the API and PostgreSQL. Nginx proxies `/api` on the app origin, and the API applies EF migrations at startup. Production TLS terminates at an operator-managed reverse proxy.

## Decisions

- **Browser architecture (agreed).** Retain `nala.session` and the same-origin REST API. External integrations use OAuth access tokens. The PWA and OAuth authorization use the same Nala accounts, password verification, and account lifecycle rules. Preserve user IDs, password hashes, memberships, roles and production data.
- **Rationale.** A public Angular OAuth client would move token handling and renewal into the browser and change the recovery path for offline replay. A BFF would keep tokens server-side and add a client and token lifecycle for a PWA whose API already authenticates its requests in the same process. The existing cookie boundary already serves that PWA. The external clients need delegated grants of their own.
- **MCP host and transport.** Host Streamable HTTP in `Nala.Api` with the official C# MCP SDK. Tool handlers call Core services directly and project their results into MCP-specific DTOs. Core remains independent of ASP.NET, OAuth and MCP packages.
- **Authorization boundaries.** REST requires the browser session for its protected routes. MCP requires an access token issued for the MCP resource. A tool call must satisfy token validation, the applicable read scope, an active grant for the user and client, and current domain authorization for the baby. Read-only is enforced by the server's tool surface and authorization policies. An integration grant confers no REST, administrative or write access.
- **Family-level consent (agreed).** The caregiver explicitly approves access to a family. The grant covers every current and future baby in that family. Joining another family requires separate consent for that family. Nala tracks one active grant per caregiver, external integration and family. Each grant can be revoked independently from Nala. Access always requires current membership in the approved family.
- **Read scope and categories (agreed).** Use one MCP read scope for baby discovery, profiles and all six activity categories in v1: feed, sleep, diaper, pump, growth and health. Health includes medication and temperature records. Exact response fields and which existing trends to expose are tool-contract decisions.
- **Future sections and data types (agreed).** Each feature spec that introduces a section or data type records whether MCP should expose it and why, following the [overview's build plan](00-overview.md#build-plan). For approved exposure, specify the fields the connector can read, how existing family consent applies, and any changes to tool schemas, consent descriptions and authorization tests.
- **Protocols.** Use Authorization Code with S256 PKCE, protected-resource and authorization-server discovery, explicit redirect URI validation, and resource-specific access token validation. Use established libraries for protocol handling and cryptography. Use OpenIddict and admit only the ChatGPT and Claude client identities and exact callbacks verified in the compatibility trial. Match client identities against the static registration allowlist. Verify against the [MCP authorization specification](https://modelcontextprotocol.io/specification/latest/basic/authorization), [ChatGPT authentication documentation](https://developers.openai.com/plugins/build/auth) and [Claude connector documentation](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp).

## Authentication and authorization flows

1. The assistant connects to the configured HTTPS MCP resource and discovers its authorization server. The client identifies itself using a supported registration mechanism and starts authorization.
2. Nala identifies the caregiver through its first-party sign-in and presents an explicit consent screen showing the signed-in account, a Switch account action, and the family being approved. A signed-out caregiver uses the existing Nala login. Verify the navigation and session behavior from both assistants with `SameSite=Strict`, including a signed-out caregiver and a browser already signed in to a different Nala account.
3. The client exchanges the authorization code and uses the resulting access token on MCP requests. OpenIddict issues encrypted access tokens that expire after five minutes. Refresh tokens rotate and have no time limit. Presenting a previously used refresh token revokes the connection and requires consent again. Browser logout leaves grants active. Password change or a completed reset revokes every grant for that caregiver. Revocation, account deletion and membership loss block subsequent reads and refreshes. A returning family member must consent again.
4. For each call the server checks the resource audience, token validity, required scope and grant. Core verifies the user's current family access. Nala filters both discovery results and direct baby lookups through the same grant and domain rules.

## User stories

- As a caregiver, I can see which integration is requesting access, which family I am approving, and what records it can read before granting access.
- As a caregiver, I can revoke one integration from Nala independently of my other connections and browser sessions.
- As a caregiver, I can ask an assistant about recorded activity and understand the time range and units behind the answer.
- As a caregiver using the installed app, I can continue to log and replay offline entries with my existing account.

## Acceptance criteria

### Browser and production compatibility

- [ ] A populated database upgrades with account IDs, password hashes, families, memberships, roles, babies, entries and pending invitations and reset links preserved.
- [ ] Existing browser sessions are usable across rollout when their ASP.NET Data Protection keys are available. Verify restart and container replacement with the configured key persistence.
- [x] Existing setup, login, logout, registration, password reset, invitations, family management and instance administration satisfy specs 02 and 03.
- [ ] Installed PWA startup, offline replay under the original user, and `/api/live` polling satisfy spec 04 across the upgrade.

### OAuth and MCP

- [x] A cookie alone cannot call MCP, and an MCP access token cannot call protected REST endpoints. Reject invalid, expired and wrong-audience tokens, and enforce read scopes and the active consent grant for each tool.
- [ ] An authorized connection can retrieve records in each of the six activity categories, including medication and temperature records, within the agreed response fields and limits.
- [x] An active family grant reaches existing babies and babies added after consent. Joining another family gives the connection access to that family's babies only after explicit consent for that family.
- [ ] Lists and direct lookups both prevent cross-family and out-of-grant access, including attempts by instance admins. Membership removal and account deletion prevent subsequent access, including through an already-issued token.
- [ ] ChatGPT and Claude can each discover the resource, sign in, consent, make a read call, refresh where configured, and observe a revocation. Exercise these flows against synthetic data on the intended user surfaces.
- [x] Applying the agreed password-change, password-reset and revocation rules blocks subsequent use of affected grants and refresh tokens within the documented time window.
- [ ] Tool responses respect query and response limits and distinguish absent, ongoing and zero-valued observations as described in the contract. Audit events omit credentials and sensitive tool payloads.

## Build slices

- [x] **1. Prove client compatibility with synthetic data.** Verify discovery, sign-in, consent, one read call, refresh and revocation with ChatGPT and Claude. Record setup separately from read availability on web, desktop and mobile. Start by evaluating the providers' published OAuth client identities and exact approved redirect URIs. Confirm the issuer library and HTTPS routing. The intended public API base is `https://nala.gjdass.fr/api/`, with MCP proposed at `https://nala.gjdass.fr/api/mcp`. Use an isolated test instance for the synthetic trial if that host holds production data. Covers the client compatibility criterion for the trial, with a repeat against Nala consent and records in slice 3.
- [x] **2. Add Nala family consent, integration settings and baby discovery.** Connect delegated authorization to existing Nala sign-in and exercise it through an authenticated baby-discovery tool. Cover the cookie and token boundaries, family grant coverage for existing and future babies, separate consent for other families, and access revocation after membership and account changes. Cover the agreed password and grant lifecycle rules and verify browser login, offline replay and live polling.
- [ ] **3. Add bounded record reads and agreed trends, then verify rollout.** Cover all six categories, direct lookup isolation, response limits, missing and ongoing values, and audit privacy. Repeat the supported connector flows with seeded Nala records. Verify the populated database upgrade, existing browser sessions across container replacement, rollback and backup/restore.

## Data

- Existing Nala entities remain the source of truth for accounts, sessions, families, memberships, babies and entries.
- OpenIddict stores client registrations, authorizations and tokens in PostgreSQL. Nala stores active grants in `integration_grants`, linked to the current family membership and an OpenIddict authorization. Removing the membership or revoking the connection removes its grant. Audit retention will be decided in slice 3.

## API and tool contracts

- The configured `NALA_PUBLIC_URL` is the HTTPS issuer origin. Its `/api/mcp` URL is the MCP resource and token audience. A bearer challenge advertises `/.well-known/oauth-protected-resource/api/mcp`. Issuer discovery at `/.well-known/oauth-authorization-server` publishes `/api/oauth/authorize` and `/api/oauth/token`.
- Consent starts with the validated OAuth request and continues through the Angular consent page. The browser reviews the request using a short-lived protected continuation. Approval is bound to the current session and protected by an antiforgery token.
- `GET /api/integrations` lists the caregiver's connections as `[{ id, clientName, familyName }]` using a browser session. `DELETE /api/integrations/{id}` revokes an owned connection and returns 204. A missing connection or one owned by another caregiver returns 404.
- `list_babies` returns the baby ID, baby name and family name for babies in active approved families.
- Proposed additional catalogue: `get_baby_profile`, `get_feed_entries`, `get_sleep_entries`, `get_diaper_entries`, `get_pump_entries`, `get_growth_entries` and `get_health_entries`. Each history tool queries one category for one baby using the matching Core service. The tools share the same MCP transport endpoint and can share pagination and range validation. Each call fetches only the requested category and returns one bounded page. Existing trend tools are an open decision.
- Specify included fields, timestamp and local-day boundaries, IANA time zones where applicable, units, missing values, running entries, pagination, and range, page and payload limits. Review free-text notes, caregiver identifiers and sensitive profile fields before exposing them.

## UI notes

The first-party consent and integration settings are available in English and French and use Angular Material. Settings lists active connections by client and family, each with its own revoke action. Consent identifies the external client and the approved family and explains that access covers all current and future babies in that family. It lists the record categories covered by the grant, including medication and temperature under Health. Revocation copy should explain that it cuts off future Nala access and that previously retrieved data can remain with the external client.

## Security and privacy

- Threats to cover include bearer-token replay, authorization-code interception, redirect abuse, browser CSRF, cross-family or out-of-grant reads, stale memberships, exposed credentials or child data in logs, excessive queries, and instructions embedded in returned notes.
- Specify rate and concurrency limits, request cancellation, MCP transport and origin handling, audit fields and retention, payload minimization, and secure storage and rotation of issuer credentials. Review client metadata retrieval for server-side request forgery if that registration method is selected.
- Cover grant cleanup and enforcement for account deletion, password changes and resets, family and baby deletion, membership loss, and any authorization racing with those changes.

## Migration, rollback and testing

- Roll out with an additive migration and delegated access enabled by default on instances configured with a canonical HTTPS origin. An explicit configuration switch disables delegated access while retaining the browser service. Verify the supported rollback against the upgraded schema, including how disabled grants are handled if the integration is re-enabled. Rehearse backup and restore under the repository's existing migration-version rules.
- Compose persists browser cookie keys and OAuth signing and encryption keys in `nala-keys`. nginx forwards OAuth discovery and the MCP endpoint. The trusted HTTPS terminator preserves the public Host and sets the forwarded scheme. The deployment smoke test verifies discovery and the bearer challenge through nginx, and browser auth with delegated access disabled.
- Cover Core policies with NUnit, boundary and lifecycle behavior with API integration tests and PostgreSQL, upgrade and rollback with real database fixtures, and the Angular settings, offline queue and live updates with frontend regressions. Pin the expected anonymous routes and add cross-scheme rejection tests.

## Out of scope

- MCP writes, timer actions, invitation or account administration, service accounts, and migration of the Angular PWA to OAuth.
- Changes to the existing rules for family membership, account creation or family data deletion.

## Open questions

1. **Tool contracts.** Which existing trends should v1 expose alongside raw history? Which profile and history fields ship, and what are the query limits?
2. **Deployment.** How do we stage and roll back the deployment in slice 3?
