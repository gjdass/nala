# Spec 17 — MCP compatibility trial

The standalone trial serves one fixed synthetic record. Its OAuth issuer, browser cookie, SQLite store and ephemeral signing and encryption keys belong to the trial process. It has no references to the Nala API, Core or database projects. Restarting the process invalidates issued credentials.

OpenIddict 7.7.2 and the MCP C# SDK passed the local interoperability tests and live reads with both providers. The trial pins each published client metadata URL and callback in operator configuration. It advertises client metadata documents and uses the public OAuth client method `none` with S256 PKCE. It never fetches a URL from an authorization request.

| Client | Published client identity | Approved redirect URI |
|---|---|---|
| ChatGPT | `https://chatgpt.com/oauth/client.json` | `https://chatgpt.com/connector_platform_oauth_redirect` |
| Claude | `https://claude.ai/oauth/mcp-oauth-client-metadata` | `https://claude.ai/api/mcp/auth_callback` |

```sh
dotnet test api/Nala.slnx --filter 'FullyQualifiedName~CompatibilityFlowTests'
```

The six NUnit tests cover discovery, the approved client and callback, S256, consent with and without a prior browser session, a synthetic read, refresh after expiry, token audience, and revocation. The built container returned the configured discovery metadata and a `401` challenge for an unauthenticated MCP request.

The full API suite passed all 1,251 tests. The solution format check and Release build also passed.

## Run the HTTPS trial

Build from the repository root:

```sh
docker build -f api/Nala.McpCompatibility/Dockerfile -t nala-mcp-compatibility api
```

Set these values in a private environment file before starting the container:

| Setting | Value |
|---|---|
| `Trial__Origin` | The trial's canonical HTTPS origin, with no trailing path. |
| `Trial__Password` | A unique random trial password with at least 24 characters. |
| `Trial__BehindTlsProxy` | `true` when the HTTPS reverse proxy is the upstream caller. |
| `Trial__Clients__0__Id` | The exact provider-published metadata URL. |
| `Trial__Clients__0__Name` | The provider name as shown on the consent page. |
| `Trial__Clients__0__Redirect` | The exact HTTPS callback from the provider's published metadata. |

Use index `1` for the second provider. Confirm the published metadata advertises the public-client method before adding its values. See [OpenAI authorization](https://developers.openai.com/plugins/build/auth) and [Claude custom connectors](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp).

On the isolated trial host, bind the container port to loopback behind the HTTPS proxy:

```sh
docker run --rm --name nala-mcp-compatibility --env-file /path/to/private-trial.env \
  -p 127.0.0.1:8099:8080 nala-mcp-compatibility
```

Forward `/api/mcp`, `/api/oauth/`, `/api/trial/revoke` and `/.well-known/` to the loopback port on the trial virtual host. Preserve the public Host header, disable response buffering for MCP, and exclude query strings and request bodies from access logs. Configure a request rate limit for the consent endpoint at the proxy. The trial SQLite store is disposable. Use a fresh container and dedicated password for each trial.

For a local trial, an [ngrok HTTPS tunnel](https://ngrok.com/docs/gateway/api-gateway/mcp-gateway) can forward to `http://127.0.0.1:8099`. Start the agent with `ngrok http http://127.0.0.1:8099 --inspect=false` and use the assigned HTTPS origin as `Trial__Origin`. Keep the synthetic trial password local and stop the agent after the test.

## Provider checks

1. Add the public trial URL ending in `/api/mcp` using the provider's published identity. Check that discovery opens the trial consent page with the expected client name.
2. Enter the trial password and approve the read. Ask the assistant to use `read_synthetic_record`; check for `synthetic-record`.
3. Wait for the two-minute access token to expire. Read again and verify that the provider renewed access without asking for consent again. Include `offline_access` if the connector has a scope configuration field.
4. Open `/api/trial/revoke` on the browser used for consent and revoke access. Try another read and verify the previous authorization can no longer read or refresh.
5. Record setup and read availability separately for each provider and surface. Repeat consent after revocation when needed.

| Client | Surface | Setup observed | Read with an existing connection |
|---|---|---|---|
| ChatGPT | Web | Discovery, sign-in, consent and callback passed. | Returned `synthetic-record`, then read again after the two-minute access token expired without signing in again. |
| ChatGPT | Desktop | Reused the connection. OpenAI documents web-only setup. | Tester confirmed. |
| ChatGPT | Mobile | Reused the connection. OpenAI documents web-only setup. | Tester confirmed. |
| Claude | Desktop | Browser sign-in, consent and callback to the desktop app passed. A trial restart required fresh sign-in. | Returned `synthetic-record`, then read again after the two-minute access token expired without signing in again. |
| Claude | Web | Tested with the existing connection. | Tester confirmed. |
| Claude | Mobile | Tested with the existing connection. | Tester confirmed. |

Provider references for surface availability are [OpenAI's custom MCP setup guide](https://help.openai.com/en/articles/12584461-connecting-custom-mcp-servers-in-chatgpt) and [Claude's remote connector guide](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp).

The intended production API base is `https://nala.gjdass.fr/api/`. Its health check answered successfully. The synthetic trial ran through a separate ngrok HTTPS endpoint with a trusted certificate. A scripted client verified discovery, consent, S256 code exchange, the issuer identifier on the callback, a streamed MCP read and refresh with each provider's published client ID. The script intercepted its own callbacks. The first Claude Desktop attempt submitted consent but did not reach the token exchange. The retry passed after allowing the approved provider's origin in the form policy so Chromium could follow the successful POST redirect. The issuer still checks the full redirect URI.

The first ChatGPT browser attempt returned 400 on consent submission after a prior Claude trial sign-in. The regression test reproduced it by withholding the existing browser cookie on the initial cross-site GET and sending it on the same-site POST. Consent now uses the same anonymous form identity on both requests and requires the trial password on every submission. The trial browser cookie authenticates only the revocation page. ChatGPT web sign-in and the live read passed on retry.

## Live revocation

After the surface checks, the HTTPS trial's `/api/trial/revoke` endpoint returned HTTP 204. A read with a previously issued access token returned HTTP 401, and refreshing with the previously issued refresh token returned `invalid_grant`. The connected ChatGPT tool had returned `synthetic-record` before revocation and requested authentication on the first call afterward. The tester confirmed that Claude also asked to reconnect on the first read after revocation.

## Nala rollout rehearsal

The populated Compose rehearsal upgraded the pre-slice-2 release, preserved accounts, password hashes, families, memberships, babies, activity records and pending links, and served browser requests after rollback to that release on the upgraded schema. The pre-upgrade cookie continued to authenticate browser and live requests across restart and container replacement with the same keys. Turning off MCP suspended reads and turning it back on restored only the active grant. The same-version PostgreSQL backup and restore preserved the seeded data and active grant. The rehearsal uses the existing backup scripts.

A scripted client also used both published OAuth registrations against an isolated Nala instance through a temporary HTTPS tunnel. It verified discovery, signed-out consent review, sign-in, authorization-code exchange with S256, the expected redirect URI, and reads of seeded profile, feed, health and trend data. With the Claude registration it also verified that the consent review reflected a different signed-in synthetic caregiver before switching to the intended account. Both registrations refreshed successfully. After revocation the issued access token received HTTP 401 and the refresh token returned `invalid_grant`.

ChatGPT and Claude in-product checks with the Nala connector, including automatic refresh and the supported desktop and mobile surfaces, remain open. The installed-PWA startup and offline replay rehearsal also remains open.
