# nala

[![CI](https://github.com/gjdass/nala/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/gjdass/nala/actions/workflows/ci.yml)

A self-hosted baby tracker for caregivers. Log activities, review history and explore trends in an installable web app.

[Handbook](docs/README.md) · [Contributing](CONTRIBUTING.md) · [Development project](https://github.com/users/gjdass/projects/1) · [Private security reports](SECURITY.md)

## Deploy with Docker Compose

Nala runs as three containers: `db` (PostgreSQL), `api` (.NET) and `web` (nginx serving the app and proxying `/api`). Only `web` publishes a port. The images are built on the host.

### Requirements

- Docker with the Compose plugin (`docker compose`)
- Git

### First start

```sh
git clone <this repository> nala
cd nala
cp .env.example .env
# edit .env: set POSTGRES_PASSWORD (and NALA_HTTP_PORT if 8080 is taken)
docker compose up -d --build
```

For local setup open `http://localhost:8080`. For remote access configure [HTTPS](#https) first. The API applies database migrations itself at startup.

| Variable | Purpose |
|---|---|
| `NALA_HTTP_PORT` | Host port the app is served on (default `8080`) |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Database created on the first start. Change the password before starting the first time: later edits don't change an existing database. |

### Password reset by email (optional)

SMTP also enables sending [invitations](docs/product/accounts.md#joining) by email. Without email, a user who forgot their password asks the admin, who generates a reset link from the settings. To let users reset it themselves ("Forgot password" on the login screen), set these in `.env`:

| Variable | Purpose |
|---|---|
| `SMTP_HOST` | SMTP server. Empty (the default) turns email reset off. |
| `SMTP_PORT` | Default `587`. |
| `SMTP_USERNAME`, `SMTP_PASSWORD` | Leave empty if the server needs no login. |
| `SMTP_FROM` | Sender, e.g. `nala@example.com` or `Nala <nala@example.com>`. Required with `SMTP_HOST`. |
| `SMTP_SECURITY` | `auto` (default: from the port and what the server offers), `starttls`, `ssl` or `none`. |
| `NALA_PUBLIC_URL` | The address users open the app at, e.g. `https://nala.example.com`; emailed links start with it. Required with `SMTP_HOST`. |

The API refuses to start when `SMTP_HOST` is set but `SMTP_FROM` or `NALA_PUBLIC_URL` is missing or invalid. Emails are sent in the background; a failure only shows in the API logs (`docker compose logs api`).

### HTTPS

The stack serves plain HTTP. Browsers only install the app and run its service worker (offline support) over HTTPS, except on `localhost`. Put your own TLS reverse proxy (Caddy, Traefik, nginx…) in front of `NALA_HTTP_PORT`.

Logging in needs HTTPS too: the session cookie is `Secure`, so over plain HTTP the browser drops it and you are never logged in (Chrome and Firefox make an exception for `http://localhost`).

### Authentik sign-in pilot

This optional pilot supports [existing Nala accounts](docs/product/accounts.md#signing-in-and-recovering-access). Review the [identity and session boundaries](docs/architecture/application.md#optional-external-identity) before enabling it.

On an isolated HTTPS staging instance, use a confidential Authentik OIDC client with the provider-specific issuer and a subject based on a stable internal identifier. Register both exact redirect URIs, using the canonical `NALA_PUBLIC_URL` origin without a trailing slash:

- `<NALA_PUBLIC_URL>/api/auth/authentik/callback` for account linking
- `<NALA_PUBLIC_URL>/api/auth/authentik/sign-in/callback` for app sign-in

Both flows use Authorization Code with S256 PKCE. App sign-in requests `openid`. Linking also requests `profile` and requires `preferred_username` or `name` for the confirmation screen. Verify that linking's `prompt=login` and `max_age=0` yield a fresh `auth_time` with the installed Authentik version. Verify the same literal issuer and subject across both flows, repeat sign-ins, and a test restore.

In `.env`, set `NALA_AUTHENTIK_ISSUER` to the exact HTTPS issuer from discovery, including any trailing slash. Supply `NALA_AUTHENTIK_CLIENT_ID` and `NALA_AUTHENTIK_CLIENT_SECRET` through protected deployment configuration. Keep `NALA_AUTHENTIK_ENABLED=false` until the staging client and proxy are ready. Set it to `true` and recreate the API container to enable both flows, then restart the `web` container to refresh nginx's upstream address. Preserve the public Host header, have the trusted TLS proxy overwrite `X-Forwarded-Proto` with `https`, and keep the Compose HTTP listener private. Omit Authentik callback request URLs, query strings, cookies, tokens, and request or response bodies from proxy logs.

A caregiver first signs in with their Nala password, opens **Settings → Account**, and chooses **Link Authentik account**. They sign in to Authentik and confirm the two accounts. On later visits they can choose **Sign in with Authentik** on the login screen. Only a confirmed active identity link grants access to the existing Nala account. Password sign-in remains available, including for invitation and MCP consent continuations.

Nala sign-out ends the current Nala session. An Authentik session can still be used the next time the caregiver chooses **Sign in with Authentik**. Verify Safari and the installed Home Screen app on an iPhone before widening the pilot. From each context, exercise success, cancellation and return after a failed redirect, including retry from the Home Screen, app relaunch, local and offline sign-out, and queued work after switching accounts.

For a lost or incorrect Authentik link, first verify the caregiver through a trusted channel. In **Settings → Instance → Accounts → Manage Authentik link**, approve the replacement and confirm with your Nala password. The former link is retired and the caregiver’s Nala sessions end. They have 30 minutes to sign in with their Nala password, choose **Link a replacement Authentik account**, and confirm their new identity. Cancel an unused approval from the same account menu. The retired pair stays reserved. Use the existing Nala reset-link flow if the caregiver needs a new local password.

If you suspect takeover, choose **Revoke compromised link**. This also revokes the caregiver’s MCP connections. The instance admin can revoke their own link and use local password access. An independently verified replacement procedure for the sole admin is a prerequisite for relying on Authentik for admin recovery.

For a routine rollback, set `NALA_AUTHENTIK_ENABLED=false`, recreate the API container, and restart the `web` container. This disables starts, callbacks, and Authentik recovery actions, and clears pending link attempts and replacement approvals. Preserve the database and `nala-keys` volume. Confirmed links, passwords, existing Nala sessions, and Nala's MCP issuer and grants remain available. Backups include confirmed and retired links and exclude pending attempts and replacement approvals. If you need to restore the previous app binary, disable Authentik first, keep the upgraded database schema and keys, and recreate both application containers from the previous build.

### ChatGPT and Claude integrations

Nala issues tokens through OpenIddict even when the Authentik pilot is enabled. See [delegated read access](docs/architecture/mcp.md) for consent, revocation and tool limits.

Set `NALA_PUBLIC_URL` to the public HTTPS origin, for example `https://nala.example.com`. Integrations are enabled by default with this configuration. The connector URL is the same origin with `/api/mcp` appended. Each caregiver approves a family in Nala and can revoke the connection in Settings. Set `NALA_MCP_ENABLED=false` to disable integrations.

Have the TLS terminator preserve the public Host header and overwrite `X-Forwarded-Proto` with `https`. Forward `/api/mcp`, `/api/oauth/` and `/.well-known/` to Nala, disable response buffering on `/api/mcp`, and exclude OAuth query strings, credentials and request bodies from proxy logs. Keep the Compose listener reachable only through the trusted proxy. The `nala-keys` volume holds browser cookie keys and the OAuth signing and encryption keys. Preserve it across container replacements and keep it private. The PostgreSQL backup scripts back up database state. Restoring connections on a replacement host also requires the issuer keys and the same HTTPS origin.

### Update

```sh
git pull
docker compose up -d --build
```

### Data

The database lives in the `nala-db` named volume. It survives `docker compose down` and rebuilds, but `docker compose down -v` deletes it.

### Backup and restore

With the stack running, from the repository:

```sh
scripts/db-backup.sh                      # writes backups/nala-<UTC timestamp>.sql.gz
scripts/db-backup.sh /path/to/file.sql.gz # or to a file of your choice
```

The backup holds the data only (gzipped SQL); the app recreates the tables itself. Keep backups somewhere safe: they contain your family's data.

To restore, start Nala on an empty database (a new host, or after `docker compose down -v` then `docker compose up -d`), let it start once, then:

```sh
scripts/db-restore.sh backups/nala-20261014T120000Z.sql.gz
```

The restore refuses to run if the database already holds data, or if it is at a different database migration than the backup (restore with the version the backup was made with, then update). It is all-or-nothing: on any error nothing is written.

### Checks

These are optional operator checks. Agents require a separate explicit request for each specific activity.

```sh
node --test "tests/**/*.test.mjs"   # compose and Dockerfile checks (needs Docker and Node)
tests/deploy/smoke.sh               # builds and starts the stack from a clean copy, checks the app and /api/health
tests/deploy/db-backup-restore.sh   # backs up, wipes the database, restores and compares
```

## Credits

Trends' growth percentile bands use the [WHO Child Growth Standards](https://www.who.int/tools/child-growth-standards) (weight, length/height and head circumference for age, birth to 5 years), from the tables of WHO's [`anthro`](https://github.com/WorldHealthOrganization/anthro) R package (GPL-3). See `web/tools/who-growth/`.
