#!/usr/bin/env bash
# Rehearse Spec 17 on a throwaway stack with synthetic accounts and records.
set -euo pipefail
umask 077

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
old="$work/baseline"
new="$work/current"
project="nala-rollout-$$"
export COMPOSE_PROJECT_NAME="$project"
export NALA_HTTP_PORT="127.0.0.1:${ROLLOUT_PORT:-18082}"
base="http://localhost:${ROLLOUT_PORT:-18082}"
origin="${base/http:/https:}"
export NALA_PUBLIC_URL="$origin"
export NALA_MCP_ENABLED=true
baseline="$(git -C "$repo" rev-parse '924746a^')"
mkdir -p "$new"

cleanup() {
  if [ -f "$new/docker-compose.yml" ]; then
    (cd "$new" && docker compose down -v --remove-orphans >/dev/null 2>&1) || true
  fi
  rm -rf "$work"
}
trap cleanup EXIT

git clone --quiet --no-checkout --local "$repo" "$old"
git -C "$old" checkout --quiet --detach "$baseline"
# Docker preserves file modes, and both services read their checked-in configuration as non-root.
chmod 0644 "$old/web/nginx.conf" "$old/api/Nala.Api/appsettings.json"
(cd "$repo" && git ls-files -z --cached --others --exclude-standard \
  | while IFS= read -r -d '' file; do [ -f "$file" ] && printf '%s\0' "$file"; done \
  | rsync -a --from0 --files-from=- ./ "$new/" \
  && rsync -a .git "$new/")

for release in "$old" "$new"; do
  cp "$release/.env.example" "$release/.env"
  cat >"$release/docker-compose.override.yml" <<YAML
services:
  api:
    image: ${project}-api:${release##*/}
    volumes:
      - nala-keys:/home/app/.aspnet
  web:
    image: ${project}-web:${release##*/}
volumes:
  nala-keys:
YAML
done

wait_healthy() {
  for _ in $(seq 1 60); do
    if curl -fsS "$base/api/health" >/dev/null 2>&1; then
      return
    fi
    sleep 2
  done
  docker compose ps >&2
  docker compose logs --tail 20 api web >&2
  echo "FAIL: stack did not become healthy" >&2
  return 1
}

fail() { echo "FAIL: $*" >&2; exit 1; }
session="$work/session"
auth=(-b "$session")
proxy=(-H 'X-Forwarded-Proto: https')

post() { curl -fsS "${auth[@]}" -H 'Content-Type: application/json' --data "$2" "$base$1"; }
require_session() {
  curl -fsS "${auth[@]}" "$base/api/auth/state" | jq -e --arg user "$user" '.user.id == $user' >/dev/null
  curl -fsS "${auth[@]}" "$base/api/live" | jq -e '.sleeps | length == 1' >/dev/null
}

cd "$old"
docker compose build
# The baseline image predates managed key storage. Enable the shared volume as a rehearsal fixture.
docker compose run --rm --no-deps --user root --entrypoint /bin/sh api -c 'chown app:app /home/app/.aspnet'
docker compose up -d --no-build
wait_healthy
password="$(openssl rand -hex 24)"
setup="$(jq -nc --arg password "$password" \
  '{email:"rollout@example.test",displayName:"Rollout Parent",language:"en",familyName:"Rollout Family",$password}')"
user="$(curl -fsS -c "$session" -H 'Content-Type: application/json' -d "$setup" "$base/api/auth/setup" | jq -er '.user.id')"
family="$(curl -fsS "${auth[@]}" "$base/api/families" | jq -er '.[0].id')"
baby="$(post /api/babies "{\"familyId\":\"$family\",\"name\":\"Rollout Baby\",\"birthDate\":\"2025-01-01\"}" | jq -er .id)"
time="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
for category in feeds diapers pumps growth-entries health-entries; do
  id="$(uuidgen | tr '[:upper:]' '[:lower:]')"
  case "$category" in
    feeds) record="{\"startTime\":\"$time\",\"kind\":\"bottle\",\"milkType\":\"formula\",\"amountMl\":80}" ;;
    diapers) record="{\"time\":\"$time\",\"wet\":true,\"dirty\":false,\"rash\":false}" ;;
    pumps) record="{\"startTime\":\"2025-02-01T00:00:00Z\",\"endTime\":\"2025-02-01T01:00:00Z\",\"leftMl\":0}" ;;
    growth-entries) record="{\"date\":\"2025-02-01\",\"kind\":\"measurement\",\"weightG\":4300}" ;;
    health-entries) record="{\"time\":\"$time\",\"temperature\":37.4}" ;;
  esac
  post "/api/$category" "$(jq -c --arg id "$id" --arg babyId "$baby" '. + {$id,$babyId}' <<<"$record")" >/dev/null
done
sleep_id="$(uuidgen | tr '[:upper:]' '[:lower:]')"
post "/api/sleeps/$sleep_id/start" "{\"babyId\":\"$baby\",\"at\":\"$time\"}" >/dev/null
invitation="$(post "/api/families/$family/invitations" '{}' | jq -er .token)"
reset="$(post "/api/admin/users/$user/reset-link" '{}' | jq -er .token)"
require_session

# Compare every field in the pre-existing data, with a stable order for every table.
snapshot() {
  docker compose exec -T db sh -c 'psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' <<'SQL'
SELECT format('SELECT %L, coalesce(jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)), ''[]'') FROM %I t;', tablename, tablename)
FROM pg_tables WHERE schemaname = 'public' AND tablename IN
 ('users','families','family_memberships','babies','feeds','sleeps','diapers','pumps',
  'growth_entries','health_entries','invitations','password_reset_tokens')
ORDER BY tablename
\gexec
SQL
}
snapshot >"$work/before"
echo "ok: seeded pre-slice-2 stack"

cd "$new"
docker compose up -d --build --force-recreate api web
wait_healthy
snapshot >"$work/upgraded"
cmp -s "$work/before" "$work/upgraded" || fail "upgrade changed existing data"
require_session
curl -fsS "$base/api/auth/invitations/$invitation" | jq -e '.expiresAt' >/dev/null
curl -fsS "$base/api/auth/password-resets/$reset" | jq -e '.email == "rollout@example.test"' >/dev/null
echo "ok: all seeded data, pending links and the pre-upgrade browser session survived"

docker compose restart api
wait_healthy
require_session
docker compose up -d --no-build --force-recreate --no-deps api web
wait_healthy
require_session
echo "ok: browser session and live polling survived restart and replacement"

switch_release() {
  (cd "$1" && docker compose up -d --no-build --force-recreate --no-deps api web)
  wait_healthy
}
switch_release "$old"
require_session
curl -fsS "${auth[@]}" "$base/api/babies/$baby/feeds" | jq -e '.entries[0].amountMl == 80' >/dev/null
switch_release "$new"
require_session
echo "ok: pre-slice-2 release served browser reads with the upgraded database"

read_tool() {
  curl -sS "${proxy[@]}" -H "Authorization: Bearer $1" -H 'Accept: application/json, text/event-stream' \
    -H 'Content-Type: application/json' -d "$(jq -nc --arg babyId "$baby" \
      '{jsonrpc:"2.0",id:1,method:"tools/call",params:{name:"get_baby_profile",arguments:{$babyId}}}')" \
    -o "$work/tool" -w '%{http_code}' "$base/api/mcp"
}

consent() {
  local client="$1" callback="$2" verifier challenge authorize review fields code
  verifier="$(openssl rand -hex 32)"
  challenge="$(printf %s "$verifier" | openssl dgst -sha256 -binary | openssl base64 -A | tr '+/' '-_' | tr -d '=')"
  authorize="$(curl -fsS "${proxy[@]}" -G -D - -o /dev/null \
    --data-urlencode "client_id=$client" --data-urlencode "redirect_uri=$callback" \
    --data-urlencode "resource=$origin/api/mcp" --data-urlencode "response_type=code" \
    --data-urlencode "scope=mcp:read offline_access" --data-urlencode "state=rollout" \
    --data-urlencode "code_challenge=$challenge" --data-urlencode "code_challenge_method=S256" "$base/api/oauth/authorize" \
    | sed -n 's/^[Ll]ocation: .*request=\([^[:space:]]*\).*/\1/p')"
  review="$(curl -fsS "${proxy[@]}" "${auth[@]}" -c "$session" "$base/api/integrations/consent?request=$authorize")"
  fields="$(jq -er --arg familyId "$family" '.fields + {$familyId, decision:"allow"} | to_entries | map((.key|@uri) + "=" + (.value|@uri)) | join("&")' <<<"$review")"
  code="$(curl -fsS "${proxy[@]}" "${auth[@]}" -D - -o /dev/null -d "$fields" "$base/api/oauth/authorize" \
    | sed -n 's/^[Ll]ocation: .*code=\([^&[:space:]]*\).*/\1/p')"
  [ -n "$code" ] || fail "OAuth consent did not return a code"
  curl -fsS "${proxy[@]}" -d grant_type=authorization_code \
    --data-urlencode "client_id=$client" --data-urlencode "redirect_uri=$callback" \
    --data-urlencode "resource=$origin/api/mcp" --data-urlencode "code=$code" \
    --data-urlencode "code_verifier=$verifier" "$base/api/oauth/token"
}

chatgpt_client="https://chatgpt.com/oauth/client.json"
claude_client="https://claude.ai/oauth/mcp-oauth-client-metadata"
chatgpt="$(consent "$chatgpt_client" "https://chatgpt.com/connector_platform_oauth_redirect")"
claude="$(consent "$claude_client" "https://claude.ai/api/mcp/auth_callback")"
chatgpt_access="$(jq -er .access_token <<<"$chatgpt")"
claude_access="$(jq -er .access_token <<<"$claude")"
[ "$(read_tool "$chatgpt_access")" = 200 ] && grep -q 'Rollout Baby' "$work/tool" || fail "ChatGPT registration could not read"
[ "$(read_tool "$claude_access")" = 200 ] && grep -q 'Rollout Baby' "$work/tool" || fail "Claude registration could not read"
revoke="$(curl -fsS "${proxy[@]}" "${auth[@]}" "$base/api/integrations" | jq -er '.[] | select(.clientName == "Claude") | .id')"
curl -fsS "${proxy[@]}" "${auth[@]}" -X DELETE "$base/api/integrations/$revoke" >/dev/null

refresh() {
  curl -sS "${proxy[@]}" -d grant_type=refresh_token --data-urlencode "client_id=$1" \
    --data-urlencode "resource=$origin/api/mcp" --data-urlencode "refresh_token=$(jq -er .refresh_token <<<"$2")" \
    "$base/api/oauth/token"
}

export NALA_MCP_ENABLED=false
switch_release "$new"
require_session
if [ "$(read_tool "$chatgpt_access")" = 200 ]; then fail "disabled MCP accepted a read"; fi
export NALA_MCP_ENABLED=true
switch_release "$new"
require_session
renewed="$(refresh "$chatgpt_client" "$chatgpt" | jq -er .access_token)"
[ "$(read_tool "$renewed")" = 200 ] && grep -q 'Rollout Baby' "$work/tool" || fail "valid grant did not resume"
[ "$(read_tool "$claude_access")" = 401 ] || fail "revoked grant resumed"
refresh "$claude_client" "$claude" | jq -e '.error == "invalid_grant"' >/dev/null
echo "ok: disabled MCP suspended reads and only the still-valid grant resumed"

snapshot >"$work/pre-backup"
scripts/db-backup.sh "$work/upgrade.sql.gz"
docker compose down
docker volume rm "${project}_nala-db" >/dev/null
docker compose up -d --no-build
wait_healthy
scripts/db-restore.sh "$work/upgrade.sql.gz"
snapshot >"$work/restored"
cmp -s "$work/pre-backup" "$work/restored" || fail "restored data differs from the upgraded source"
require_session
[ "$(read_tool "$renewed")" = 200 ] && grep -q 'Rollout Baby' "$work/tool" || fail "restored grant could not read"
echo "ok: same-version backup and restore retained browser and delegated access"
