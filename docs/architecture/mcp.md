# Delegated read access

Nala hosts Streamable HTTP at `/api/mcp`. Nala's OpenIddict issuer uses the [configured HTTPS origin](../../README.md#chatgpt-and-claude-integrations). Authentik app sign-in does not change the issuer. Protected resource discovery at `/.well-known/oauth-protected-resource/api/mcp` leads to authorization server discovery, `/api/oauth/authorize` and `/api/oauth/token`.

Allow only registered ChatGPT and Claude identities and exact callbacks. Use authorization code with S256 PKCE. Consent shows the account, client and family. Bind approval to the current session and password-derived credential stamp with antiforgery protection. A caregiver grants one client access to all current and future babies of one family. Each additional family requires explicit consent.

Require a valid bearer token for the exact MCP resource, `mcp:read`, an active user/client/family grant and current domain access for lists and direct reads. Browser cookies alone cannot call tools. MCP tokens confer no REST, write or administrative access. Encrypted access tokens last five minutes. Refresh tokens rotate without a fixed expiry. Reuse revokes the connection.

Settings lists and revokes owned connections individually. Revoking stops reads and refresh, including with issued tokens. Previously retrieved data can remain with the client. Password changes, completed resets and account deletion invalidate grants. Losing membership ends that family's grant even after rejoining. Browser logout preserves grants. Disabling MCP suspends access and only still-valid grants can resume.

## Read surface

- `list_babies` returns baby IDs, names and family names. `get_baby_profile` adds birth date and birth measurements to baby ID and name, omitting sex.
- `get_<category>_entries` covers feed, sleep, diaper, pump, growth and health, including recorded medication and temperature. Return entry IDs and structured [activity fields](../product/logging.md), including food and custom milestone text. Omit general notes, caregiver IDs and internal metadata. Treat free text as untrusted.
- History requires one baby and at most 90 days, start inclusive and end exclusive. Use timestamp offsets for timed records and calendar dates for growth. Filter before paging. Return newest first, default 20, limit 1–50. Continue after the last returned record with the same baby, category and range.
- `get_<category>_trends` covers the five [trend categories](../product/reporting.md). Use inclusive dates up to 366 days and an IANA zone for timed results. Limit to 10,000 source records. Request a narrower range if the result cannot fit.
- Preserve zero, null and ongoing timers distinctly. Cap serialized tool data at 64 KiB, shortening history pages as needed. Allow 60 calls per minute and two concurrent calls per grant. Audit time, tool, outcome and duration without arguments, credentials or child data. Operators retain audit logs for 30 days.
