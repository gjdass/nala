# Application boundaries

Angular and the ASP.NET Core API share an origin through nginx. The production service worker caches the app shell. Keep authentication exchanges, OAuth authorization and consent network-only. Browser identity comes from `GET /api/auth/state`. The protected Secure, HttpOnly, SameSite=Strict `nala.session` cookie identifies the user and session. Each authenticated request validates the PostgreSQL session and loads the current user. Sessions expire after 90 idle days.

The API maps DTOs and calls infrastructure-independent Core services. SQL implements repositories in PostgreSQL with EF migrations applied on startup. Each activity has its own storage and endpoints. Resolve entry → baby → family and check current membership in Core for every access, including direct ID lookups. Return 404 for unknown and inaccessible babies alike. [Family roles](../product/accounts.md) also apply to instance administrators. [MCP](mcp.md) adds delegated checks.

## Optional external identity

Follow the [pilot configuration and rollback procedure](../../README.md#authentik-sign-in-pilot). The API handles code exchange with S256 PKCE and validates state, correlation, nonce, signature, lifetime, issuer and audience. Keep provider tokens out of Angular, browser storage and Nala sessions. Sign-in requires an active exact issuer and subject pair. Preserve issuer spelling and stable subjects across restores. Email, display name and provider groups cannot establish identity or authorization.

Linking requires a short-lived one-use intent bound to the initiating session, fresh provider proof and same-origin antiforgery-protected confirmation. Recheck the original session after cross-site navigation. Enforce unique pairs and one active link per user. Retired pairs remain reserved. Routine replacement ends sessions and retains delegated grants. Compromise revocation ends both. Never rely on upstream logout to revoke Nala sessions.

## Maintenance

Use the [API](../../api/AGENTS.md) and [web](../../web/AGENTS.md) conventions for layer details. Follow the [operator guide](../../README.md#backup-and-restore) for data backups. The database and protected key volume have separate lifecycles. Preserve both and the origin across upgrades. Keep callback URLs, tokens, cookies, request bodies and family data out of logs.
