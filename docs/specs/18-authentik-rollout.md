# Authentik app sign-in rollout

This checklist covers the app-side pilot in [spec 18](18-authentik-sign-in.md). Nala continues to issue and validate its MCP credentials. Password sign-in and local recovery remain available throughout the pilot.

Use this checklist during [authorized app release qualification](18-authentik-sign-in.md#app-sign-in-activation).

## Prepare the pilot

1. Build the candidate images and rehearse an upgrade with synthetic accounts and data. Back up PostgreSQL with `scripts/db-backup.sh` and back up the `nala-keys` volume separately. Record the prior app images for rollback. Keep the current public origin and MCP configuration.
2. On Authentik 2026.11, set `AUTHENTIK_WEB__BASE_URL` to the public HTTPS origin of Authentik. Create a dedicated confidential OAuth2/OIDC provider and associate it with a dedicated application. Use a per-provider issuer, a stable internal subject such as the Authentik user UUID, and an asymmetric signing key with public JWKS. Allow Authorization Code with S256 PKCE. Add the `openid` and `profile` scope mappings and include claims in the ID token so linking can display `preferred_username` or `name`.
3. Register two strict HTTPS redirect URIs on the existing Nala origin. Append `/api/auth/authentik/callback` for linking and `/api/auth/authentik/sign-in/callback` for sign-in. Keep the issuer hostname, application slug, issuer mode and subject mode stable. Use an approved recovery and relink procedure if an identity identifier must change.
4. Configure the API through the protected Compose environment. Use the exact discovery `issuer` value, including its trailing slash when present, and the existing canonical Nala HTTPS origin without a path.

   ```dotenv
   NALA_PUBLIC_URL=<existing Nala HTTPS origin>
   NALA_AUTHENTIK_ENABLED=false
   NALA_AUTHENTIK_ISSUER=<exact Authentik discovery issuer>
   NALA_AUTHENTIK_CLIENT_ID=<dedicated Nala client ID>
   NALA_AUTHENTIK_CLIENT_SECRET=<secret from protected configuration>
   ```

5. Verify that the API and caregiver devices can reach Authentik over trusted HTTPS. The TLS terminator must preserve the public Host header and overwrite `X-Forwarded-Proto` with `https`. Keep the Compose HTTP listener behind the trusted proxy. Exclude Authentik callback queries, cookies, codes, tokens, and request and response bodies from proxy logs.

## Activate and verify

1. On synthetic staging, set `NALA_AUTHENTIK_ENABLED=true`. Run `docker compose up -d --no-deps --force-recreate api` followed by `docker compose restart web` to refresh the proxy. Confirm that password sign-in and MCP discovery still work and that the login page offers Authentik.
2. With one synthetic caregiver, sign in locally and open **Settings → Account → Link Authentik account**. Re-enter the Nala password and sign in to Authentik. Check that an existing Authentik session still requires fresh proof for linking, that the provider returns a fresh `auth_time`, and that the review identifies both accounts before confirmation.
3. Sign out locally and use **Sign in with Authentik**. Check the same Nala account ID, family permissions and entries. Repeat, including after a test restore of the provider. Confirm that an unlinked or cancelled attempt returns to password sign-in and that the issuer being unavailable leaves password sign-in usable. Rehearse administrator-approved replacement and incident revocation on synthetic accounts.
4. Run the iPhone checks below on the intended Safari and iOS versions. Once the checks pass, restrict any approved live pilot to verified caregivers through Authentik access policy. Keep the Nala password option available. Establish independent recovery for the sole administrator before relying on Authentik for that account or making Authentik preferred.

### iPhone checks

Run these in Safari and from the installed Home Screen app. Record the device and iOS version and which app or browser context receives the callback.

- Complete first-time linking and later sign-in. Confirm the signed-in Nala account after foregrounding and after closing and reopening the Home Screen app.
- Cancel a sign-in or interrupt the redirect. If it opened Safari from the Home Screen app, go back to the Home Screen app and retry. Check that password sign-in is accessible in Safari as a fallback.
- Sign out online, then repeat while offline and retry after reconnecting. While an offline sign-out is pending, switch accounts in another tab and verify that retry leaves the other account signed in and leaves both accounts’ queued writes alone. Confirm only the matching account can replay its own queued work after a fresh auth-state check.

## Roll back

1. Set `NALA_AUTHENTIK_ENABLED=false`. Run `docker compose up -d --no-deps --force-recreate api` followed by `docker compose restart web` to refresh the proxy. Verify the password sign-in page, existing local sessions, and MCP discovery. Authentik starts, callbacks and recovery actions become unavailable, and pending link attempts and recovery approvals are cleared.
2. For a binary rollback, keep the newer database schema, PostgreSQL data and `nala-keys` volume. Deploy the saved prior images with the flag disabled. Verify password login, a pre-existing session, the MCP signing keys and a synthetic account’s existing family data.
3. For a security incident, revoke the affected link, sessions and MCP grants before disabling the pilot when possible. Use the existing password recovery procedure to end affected sessions if the feature has already been disabled. Retain retired pairs. Restore database and key backups only for disaster recovery, accounting for any later writes.
