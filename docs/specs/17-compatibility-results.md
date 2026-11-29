# Spec 17 — MCP compatibility trial

The standalone trial serves one fixed synthetic record. Its OAuth issuer, browser cookie, SQLite store and ephemeral signing and encryption keys belong to the trial process. It has no references to the Nala API, Core or database projects. Restarting the process invalidates issued credentials.

OpenIddict 7.7.2 and the MCP C# SDK passed the local interoperability tests with a synthetic OAuth client. The trial pins the published client metadata URL and callback in operator configuration. It advertises client metadata documents and uses the public OAuth client method `none` with S256 PKCE. It never fetches a URL from an authorization request. Provider support for this exact configuration remains to be verified.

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

| Client | Surface | Result |
|---|---|---|
| ChatGPT | Web | Passed discovery, browser sign-in, consent, callback, and a read returning `synthetic-record`. The tester confirmed another successful read after the two-minute access token expired, without signing in again. Live revocation is pending. |
| ChatGPT | Desktop, mobile | Pending live trial |
| Claude | Desktop | Passed browser sign-in, consent, callback to the desktop app, and a read returning `synthetic-record`. A restart required fresh sign-in. The tester then confirmed another successful read after the two-minute access token expired, without signing in again. Live revocation is pending. |
| Claude | Web, mobile | Pending live trial |

The intended production API base is `https://nala.gjdass.fr/api/`. Its health check answered successfully. The synthetic trial ran through a separate ngrok HTTPS endpoint with a trusted certificate. A scripted client verified discovery, consent, S256 code exchange, the issuer identifier on the callback, a streamed MCP read and refresh with each provider's published client ID. The script intercepted its own callbacks. The first Claude Desktop attempt submitted consent but did not reach the token exchange. The retry passed after allowing the approved provider's origin in the form policy so Chromium could follow the successful POST redirect. The issuer still checks the full redirect URI.

The first ChatGPT browser attempt returned 400 on consent submission after a prior Claude trial sign-in. The regression test reproduced it by withholding the existing browser cookie on the initial cross-site GET and sending it on the same-site POST. Consent now uses the same anonymous form identity on both requests and requires the trial password on every submission. The trial browser cookie authenticates only the revocation page. ChatGPT web sign-in and the live read passed on retry.

## Finish slice 1

1. Verify whether the connected tools are available on ChatGPT desktop and mobile and on Claude web and mobile. Run a read where available, and record product or account restrictions separately from server failures.
2. After the surface checks, use `/api/trial/revoke` in the trial browser to revoke all synthetic grants. Confirm both provider connections lose access on the next read. NUnit already verifies rejection of both the previously issued access token and refresh token after revocation.
3. Update the results and tick slice 1 only after those checks. The main connector criterion in spec 17 stays open until slice 3 repeats the supported flows against Nala consent and synthetic Nala records.
