# Application boundaries

Angular and the ASP.NET Core API share an origin through nginx. The production service worker caches the app shell. Keep authentication exchanges, OAuth authorization and consent network-only. Browser identity comes from `GET /api/auth/state`. The protected Secure, HttpOnly, SameSite=Strict `nala.session` cookie identifies the user and session. Each authenticated request validates the PostgreSQL session and loads the current user. Sessions expire after 90 idle days.

The API maps DTOs and calls infrastructure-independent Core services. SQL implements repositories in PostgreSQL with EF migrations applied on startup. Each activity has its own storage and endpoints. Resolve entry → baby → family and check current membership in Core for every access, including direct ID lookups. Return 404 for unknown and inaccessible babies alike. [Family roles](../product/accounts.md) also apply to instance administrators. [MCP](mcp.md) adds delegated checks.

For activity lists, check that the baby exists and the caller belongs to its family in one query before reading entries. Operations that need the tracked baby and the caller’s role still use `FamilyAccess.ForBabyAsync`. Each `GET /api/live` resolves the caller’s authorized baby IDs across all families once, then reads feeds, sleeps and pumps sequentially on the shared database context. Empty access returns three empty lists. The next poll checks membership again.

## Activity lists

`GET /api/babies/{babyId}/{section}` accepts optional `from` (inclusive) and `to` (exclusive) query parameters. Either may be omitted. Omit both to list all accessible entries for that baby and section.

| Section | Value compared | Bound format |
| --- | --- | --- |
| `feeds`, `sleeps`, `pumps` | Start time | ISO timestamp with seconds and an explicit offset or `Z` |
| `diapers`, `health-entries` | Entry time | Same timestamp format |
| `growth-entries` | Calendar date | `YYYY-MM-DD` |

Malformed bounds return HTTP 400 with an `invalid` error on the offending field. When both are present, `to` must be later than `from`. The API filters before paging and returns complete `entries` newest first and a `next` cursor, null at the end. Repeat the same bounds on each request with `cursor`, including retries. The default `limit` is 20, clamped to 1–50.

## Optional external identity

Follow the [pilot configuration and rollback procedure](../../README.md#authentik-sign-in-pilot). The API handles code exchange with S256 PKCE and validates state, correlation, nonce, signature, lifetime, issuer and audience. Keep provider tokens out of Angular, browser storage and Nala sessions. Sign-in requires an active exact issuer and subject pair. Preserve issuer spelling and stable subjects across restores. Email, display name and provider groups cannot establish identity or authorization.

Linking requires a short-lived one-use intent bound to the initiating session, fresh provider proof and same-origin antiforgery-protected confirmation. Recheck the original session after cross-site navigation. Enforce unique pairs and one active link per user. Retired pairs remain reserved. Routine replacement ends sessions and retains delegated grants. Compromise revocation ends both. Never rely on upstream logout to revoke Nala sessions.

## Maintenance

Use the [API](../../api/AGENTS.md) and [web](../../web/AGENTS.md) conventions for layer details. Follow the [operator guide](../../README.md#backup-and-restore) for data backups. The database and protected key volume have separate lifecycles. Preserve both and the origin across upgrades. Keep callback URLs, tokens, cookies, request bodies and family data out of logs.
