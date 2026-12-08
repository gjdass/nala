#!/usr/bin/env bash
# End-to-end deployment check: builds and starts the stack from a simulated clean
# clone (tracked + unignored files and .git), then checks nginx, the SPA fallback,
# the API health through the single published port and the commit stamped in the
# web build. Needs Docker.
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
project="nala-smoke-$$"
port="${SMOKE_PORT:-18080}"

cleanup() {
  (cd "$work" && docker compose -p "$project" down -v --remove-orphans >/dev/null 2>&1) || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }

echo "Copying a clean tree to $work"
(cd "$repo" && git ls-files -z --cached --others --exclude-standard \
  | while IFS= read -r -d '' f; do [ -e "$f" ] && printf '%s\0' "$f"; done \
  | rsync -a --from0 --files-from=- ./ "$work/" \
  && rsync -a .git "$work/")
commit="$(git -C "$repo" rev-parse --short HEAD)"

cd "$work"
# A restrictive checkout must still produce images readable by their non-root runtime users.
chmod 600 api/Nala.Api/appsettings.json web/nginx.conf
cp .env.example .env
sed -i.bak "s/^NALA_HTTP_PORT=.*/NALA_HTTP_PORT=$port/" .env && rm .env.bak

printf 'NALA_PUBLIC_URL=https://localhost:%s\n' "$port" >> .env
docker compose -p "$project" up -d --build

base="http://localhost:$port"

echo "Waiting for $base/api/health"
health=""
for _ in $(seq 1 60); do
  health="$(curl -fsS "$base/api/health" 2>/dev/null || true)"
  [ "$health" = '{"status":"ok"}' ] && break
  sleep 2
done
[ "$health" = '{"status":"ok"}' ] || { docker compose -p "$project" logs; fail "/api/health returned '$health'"; }
echo "ok: /api/health -> $health"

index="$(curl -fsS "$base/")" || fail "GET / failed"
grep -q '<nala-root' <<<"$index" || fail "GET / is not the Angular index.html"
echo "ok: / serves index.html"

deep="$(curl -fsS "$base/some/deep/link")" || fail "GET /some/deep/link failed"
[ "$deep" = "$index" ] || fail "SPA fallback does not serve index.html"
echo "ok: SPA fallback"

curl -fsS -o /dev/null "$base/ngsw.json" || fail "GET /ngsw.json failed (no service worker build?)"
echo "ok: service worker manifest served"

docker compose -p "$project" exec -T web sh -c "grep -lq \"$commit\" /usr/share/nginx/html/*.js" \
  || fail "the web build is not stamped with commit $commit"
echo "ok: web build stamped with commit $commit"

# nginx sees the same Host and scheme header as it would behind the HTTPS terminator.
https_proxy=(-H 'X-Forwarded-Proto: https')
authentik_status="$(curl -sS "${https_proxy[@]}" -o /dev/null -w '%{http_code}' "$base/api/auth/authentik")"
[ "$authentik_status" = 404 ] || fail "default-off Authentik link status returned $authentik_status"
echo "ok: default-off Authentik link status reaches the API without an nginx redirect"

metadata="$(curl -fsS "${https_proxy[@]}" "$base/.well-known/oauth-protected-resource/api/mcp")"
grep -Fq "https://localhost:$port/api/mcp" <<<"$metadata" || fail "MCP resource discovery advertises the wrong URL"
issuer="$(curl -fsS "${https_proxy[@]}" "$base/.well-known/oauth-authorization-server")"
grep -Fq "https://localhost:$port/api/oauth/token" <<<"$issuer" || fail "OAuth discovery advertises the wrong token endpoint"
jwks="$(curl -fsS "${https_proxy[@]}" "$base/.well-known/jwks")"
grep -q '"keys"' <<<"$jwks" || fail "OAuth signing keys were not served"
challenge="$(curl -sS "${https_proxy[@]}" -D - -o /dev/null "$base/api/mcp")"
grep -q ' 401 ' <<<"$challenge" || fail "MCP did not require a token"
grep -iq 'www-authenticate: .*resource_metadata=' <<<"$challenge" || fail "MCP response did not advertise discovery"
curl -fsS -D - -o /dev/null "$base/integrations/consent" | grep -iq 'content-security-policy:.*frame-ancestors' \
  || fail "consent shell is missing its frame policy"
echo "ok: MCP discovery and challenge through nginx"

NALA_MCP_ENABLED=false docker compose -p "$project" up -d --no-deps api
disabled=""
for _ in $(seq 1 30); do
  disabled="$(curl -fsS "$base/api/auth/state" 2>/dev/null || true)"
  if grep -q '"setupRequired":true' <<<"$disabled" && ! grep -q '"integrationsEnabled":true' <<<"$disabled"; then
    break
  fi
  sleep 2
done
grep -q '"setupRequired":true' <<<"$disabled" || fail "browser auth state is unavailable when MCP is disabled"
! grep -q '"integrationsEnabled":true' <<<"$disabled" || fail "the MCP setting did not disable the feature"
disabled_status="$(curl -sS "${https_proxy[@]}" -o /dev/null -w '%{http_code}' "$base/.well-known/oauth-protected-resource/api/mcp")"
[ "$disabled_status" != 200 ] || fail "disabled MCP still served discovery"
echo "ok: browser auth remains available when MCP is disabled"

echo "Smoke test passed"
