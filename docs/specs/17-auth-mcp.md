# 17 — Authentication modernization and read-only MCP

Status: in progress

[Spec 18](18-authentik-sign-in.md#mcp-migration-after-app-sign-in) proposes qualifying Authentik as the MCP authorization server after app sign-in. The issuer and consent contract described here applies until the compatibility and revocation gates pass and the cutover is verified.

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
- **Read scope and categories (agreed).** Use one MCP read scope for baby discovery, profiles, history across all six activity categories, and the existing Feed, Sleep, Diaper, Pump and Growth trends. Health history includes medication and temperature records.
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

- [x] A populated database upgrades with account IDs, password hashes, families, memberships, roles, babies, entries and pending invitations and reset links preserved.
- [x] Existing browser sessions are usable across rollout when their ASP.NET Data Protection keys are available. Verify restart and container replacement with the configured key persistence.
- [x] Existing setup, login, logout, registration, password reset, invitations, family management and instance administration satisfy specs 02 and 03.
- [ ] Installed PWA startup, offline replay under the original user, and `/api/live` polling satisfy spec 04 across the upgrade.

### OAuth and MCP

- [x] A cookie alone cannot call MCP, and an MCP access token cannot call protected REST endpoints. Reject invalid, expired and wrong-audience tokens, and enforce read scopes and the active consent grant for each tool.
- [x] An authorized connection can retrieve the baby profile and records in each of the six activity categories, including medication and temperature records, within the agreed response fields and limits.
- [x] An authorized connection can retrieve all five trend categories for a range of up to 366 days, subject to the source-record and response limits. Timed trends follow local-day boundaries in the requested IANA time zone, including on clock changes. Growth returns dated measurements and milestones.
- [x] An active family grant reaches existing babies and babies added after consent. Joining another family gives the connection access to that family's babies only after explicit consent for that family.
- [x] Lists and direct lookups both prevent cross-family and out-of-grant access, including attempts by instance admins. Membership removal and account deletion prevent subsequent access, including through an already-issued token.
- [ ] ChatGPT and Claude can each discover the resource, sign in, consent, make a read call, refresh where configured, and observe a revocation. Exercise these flows against synthetic data on the intended user surfaces.
- [x] Applying the agreed password-change, password-reset and revocation rules blocks subsequent use of affected grants and refresh tokens within the documented time window.
- [x] Tools enforce query, response, rate and concurrency limits and distinguish absent, ongoing and zero-valued observations as described in the contract. Audit events omit credentials and sensitive tool payloads.
- [x] The rollout rehearsal verifies rollback on the upgraded schema and backup and restore at the same migration version. Disabling MCP suspends delegated access while the browser service continues. Re-enabling resumes access only for grants that are still valid.

## Build slices

- [x] **1. Prove client compatibility with synthetic data.** Verify discovery, sign-in, consent, one read call, refresh and revocation with ChatGPT and Claude. Record setup separately from read availability on web, desktop and mobile. Start by evaluating the providers' published OAuth client identities and exact approved redirect URIs. Confirm the issuer library and HTTPS routing. The intended public API base is `https://nala.gjdass.fr/api/`, with MCP proposed at `https://nala.gjdass.fr/api/mcp`. Use an isolated test instance for the synthetic trial if that host holds production data. Covers the client compatibility criterion for the trial, with a repeat against Nala consent and records in slice 3.
- [x] **2. Add Nala family consent, integration settings and baby discovery.** Connect delegated authorization to existing Nala sign-in and exercise it through an authenticated baby-discovery tool. Cover the cookie and token boundaries, family grant coverage for existing and future babies, separate consent for other families, and access revocation after membership and account changes. Cover the agreed password and grant lifecycle rules and verify browser login, offline replay and live polling.
- [ ] **3. Add bounded record reads and trends, then verify rollout.** Cover all six history categories, all five trend categories, direct lookup isolation, limits, absent and ongoing values, true zeroes, and audit privacy. Repeat the supported connector flows with seeded Nala records. Verify the populated database upgrade, browser sessions across container replacement, installed PWA behavior, rollback, grant suspension and resumption, and backup and restore.

## Data

- Existing Nala entities remain the source of truth for accounts, sessions, families, memberships, babies and entries.
- OpenIddict stores client registrations, authorizations and tokens in PostgreSQL. Nala stores active grants in `integration_grants`, linked to the current family membership and an OpenIddict authorization. Removing the membership or revoking the connection removes its grant. Slice 3 uses the existing schema and adds no migrations.

## API and tool contracts

- The configured `NALA_PUBLIC_URL` is the HTTPS issuer origin. Its `/api/mcp` URL is the MCP resource and token audience. A bearer challenge advertises `/.well-known/oauth-protected-resource/api/mcp`. Issuer discovery at `/.well-known/oauth-authorization-server` publishes `/api/oauth/authorize` and `/api/oauth/token`.
- The PWA service worker excludes `/api/oauth/authorize` and `/integrations/consent` from its app-shell navigation fallback. The browser loads the authorization request from the issuer and the consent page with its HTTP security headers.
- Consent starts with the validated OAuth request and continues through the Angular consent page. The browser reviews the request using a short-lived protected continuation. Approval is bound to the current session and protected by an antiforgery token.
- `GET /api/integrations` lists the caregiver's connections as `[{ id, clientName, familyName }]` using a browser session. `DELETE /api/integrations/{id}` revokes an owned connection and returns 204. A missing connection or one owned by another caregiver returns 404.
- `list_babies` returns the baby ID, baby name and family name for babies in active approved families.
- `get_baby_profile` returns the baby ID, name, birth date, birth weight in grams, birth length in centimetres and birth head circumference in centimetres. Sex is omitted.
- Serialized tool data is limited to 64 KiB per response.

### History

Each history tool reads one category for one baby through the matching Core service. Each record includes its ID and the fields below. General notes, caregiver identifiers and internal metadata are omitted from tool responses.

| Tool | Record fields |
|---|---|
| `get_feed_entries` | Start time and kind. Breastfeed includes end time, seconds per side and running side. Bottle includes milk type and volume in ml. Solids includes food, meal type and reaction. |
| `get_sleep_entries` | Start and end times. |
| `get_diaper_entries` | Time, wet, dirty, rash, colour and consistency. |
| `get_pump_entries` | Start and end times and left and right volumes in ml. |
| `get_growth_entries` | Calendar date, kind, weight in grams, length and head circumference in centimetres, milestone and custom milestone title. |
| `get_health_entries` | Time, medication name, recorded dose amount and unit, and temperature in °C. |

- The required range is at most 90 days. Its start is inclusive and its end exclusive. Timed records use their event time or start time in UTC. Growth uses calendar dates without a time zone.
- Each call returns one newest-first page. The default is 20 records. A supplied limit outside 1–50 is a validation error. PostgreSQL applies the range before paging. The cursor is scoped to the baby, category and range. If the 64 KiB serialized tool data limit requires a smaller page, the continuation starts after the last record actually returned.
- Missing values are `null`. Recorded zeroes remain zero. A null end time on a timer record indicates that it is ongoing.

### Trends

- Expose the five existing trend results from [spec 12](12-trends.md#architecture) for one baby and one category per call via `get_feed_trends`, `get_sleep_trends`, `get_diaper_trends`, `get_pump_trends` and `get_growth_trends`. Feed, Sleep, Diaper and Pump return daily aggregates for the requested IANA time zone. Growth returns dated measurements, including recorded birth measurements in range, and milestones with custom titles. WHO reference bands are outside the MCP results.
- `from` and `to` are inclusive dates. The maximum range is 366 days. Timed trends use local dates and Growth uses calendar dates without a time zone. Use the existing aggregation rules for durations spanning local midnight, missing days and true zeroes.
- A trend query is limited to 10,000 source records and 64 KiB of serialized tool data. If either cap is reached and the complete result cannot be returned, ask the caller for a narrower date range.

## UI notes

The first-party consent and integration settings are available in English and French and use Angular Material. Settings lists active connections by client and family, each with its own revoke action. Consent identifies the external client and the approved family and explains that access covers all current and future babies in that family. It lists the record categories covered by the grant, including medication and temperature under Health. Revocation copy should explain that it cuts off future Nala access and that previously retrieved data can remain with the external client.

## Security and privacy

- Threats to cover include bearer-token replay, authorization-code interception, redirect abuse, browser CSRF, cross-family or out-of-grant reads, stale memberships, exposed credentials or child data in logs, excessive queries, and instructions embedded in returned text such as food names and custom milestone titles.
- Each active grant can make up to 60 tool calls per minute and run up to two calls concurrently. Propagate request cancellation to Core and PostgreSQL. Retain the existing HTTPS and origin checks and use the configured issuer key storage.
- Tool audit events record timestamp, tool name, outcome and duration. Omit credentials, raw arguments and child data. Operators retain these application logs for 30 days.
- Cover grant cleanup and enforcement for account deletion, password changes and resets, family and baby deletion, membership loss, and any authorization racing with those changes.

## Migration, rollback and testing

- Rehearse the existing additive integration-grants migration on an isolated local stack seeded with synthetic data under the pre-slice-2 release. Upgrade the stack and verify rollback to that release against the upgraded schema. Rehearse backup and restore at the same migration version.
- Delegated access is enabled by default on instances configured with a canonical HTTPS origin. `NALA_MCP_ENABLED=false` suspends delegated access while the browser service continues. Re-enabling MCP resumes access only for grants that are still valid.
- Compose persists browser cookie keys and OAuth signing and encryption keys in `nala-keys`. nginx forwards OAuth discovery and the MCP endpoint. The trusted HTTPS terminator preserves the public Host and sets the forwarded scheme. The deployment smoke test verifies discovery and the bearer challenge through nginx, and browser auth with delegated access disabled.
- Use a temporary HTTPS tunnel to the isolated stack for the live ChatGPT and Claude checks. Repeat discovery, sign-in, consent, seeded reads, refresh and revocation. Include a signed-out browser and one already signed in to a different Nala account. Record setup and read availability on the intended surfaces in the compatibility results.
- Add NUnit API coverage for history fields, profile and history isolation, revocation of issued access, missing and ongoing values, true zeroes, all five trends, invalid ranges and cursors, response size, throttling and audit privacy. Exercise range filtering before paging in the six PostgreSQL repositories, including entries that share a timestamp. Test migration of a populated database and use a Compose rehearsal to check cookie survival across restart and container replacement.
- Reuse the existing Angular offline queue, live sync and PWA tests. During the upgrade rehearsal verify installed startup, replay under the original account, and `/api/live` polling. Run the full API and web suites, tooling tests, lint, builds and deployment checks before marking the slice complete. Slice 3 adds no dependencies or Angular components.

## Out of scope

- MCP writes, timer actions, invitation or account administration, service accounts, and migration of the Angular PWA to OAuth.
- Changes to the existing rules for family membership, account creation or family data deletion.
