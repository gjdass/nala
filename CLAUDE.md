# Nala

Open source baby tracker PWA for parents, self-hostable with Docker. It tracks a baby's feedings, sleep, diapers, growth and milestones over time. Licensed GPL-3.0.

## Stack

| Layer    | Tech                                                    | Folder |
|----------|---------------------------------------------------------|--------|
| Frontend | Angular PWA + Angular Material                          | `web/` |
| Backend  | C# / ASP.NET Core Web API                               | `api/` |
| Database | PostgreSQL via Entity Framework Core (Npgsql)           | —      |
| Deploy   | Docker Compose (`db`, `api`, `web`)                     | root   |

`web/CLAUDE.md` and `api/CLAUDE.md` hold the layer-specific rules. Read them when working in those folders.

## Repository layout

```
docker-compose.yml     # prod stack: db + api + web
.env.example           # every variable compose needs, with safe placeholder values
web/                   # Angular app (own Dockerfile)
api/                   # .NET solution (own Dockerfile)
scripts/               # operator scripts (database backup/restore)
tests/deploy/          # deployment checks
```

Deployment checks (from the root, Docker needed): `node --test "tests/**/*.test.mjs"` (compose and Dockerfiles), `tests/deploy/smoke.sh` (full stack from a clean copy), `tests/deploy/db-backup-restore.sh` (backup → fresh database → restore).

## Development workflow

Use test-driven development for features and bug fixes.

1. Write a meaningful test for the expected behavior or bug. Run it and confirm it fails for the expected reason.
2. Implement the minimum change to make it pass. Run the affected tests as you iterate and refactor as needed.
3. Verify the final change using the gate below, commit on the task's required branch, and stop.

### Implementation verification

- Test observable behavior and contracts, including affected security and authorization rules. Reuse coverage, fixtures and runners. Add tests where coverage is missing and prefer unit tests when sufficient. Use the existing PostgreSQL fixtures for database-specific behavior and deterministic fakes, mocks or synthetic protocol fixtures for external dependencies where sufficient. Justify new testing frameworks or infrastructure.
- Run one final pass of the full suites for affected layers, including relevant tooling tests, lint and build. Equivalent successful CI checks covering the final changes satisfy the checks they actually ran. Run any uncovered checks separately. If a check fails, diagnose with focused runs and repeat only checks that failed or whose relevant inputs changed. Reuse successful results while those inputs are unchanged.
- For migrations, follow the mandatory schema and backup compatibility checks in [the API instructions](api/CLAUDE.md#conventions). The required backup/restore check is part of migration verification. Use existing deployment checks when a changed infrastructure contract requires them.
- For documentation-only work, review the diff for correctness and consistency.

### Release qualification

Release qualification is a separately authorized activity. Where applicable, the spec records its gates and the production activation or cutover they block. A slice can be complete with qualification pending. A broad request to verify functionality or a release gate in a spec does not authorize staging or release work.

Routine implementation excludes production Docker builds, temporary Compose stacks, databases outside the existing test infrastructure, real third-party deployments such as Authentik, temporary HTTPS, browser or device end-to-end tests, browser installation and extra testing dependencies, deployment, upgrade or rollback rehearsals, backup/restore rehearsals beyond mandatory migration checks, additional security audits and disposable test scripts or infrastructure. Run these only when the approved task specifically includes them or when an affected infrastructure contract requires the check within the approved scope. For work beyond that scope, explain why it is needed, record it as outstanding and request authorization first.

Prefer reusable, deterministic automation for complex verification. Report which checks passed, failed, were blocked or remain pending. Satisfy the applicable release gates before activation or cutover. Mark a check passed only with evidence from an executed check.

### Execution boundaries

Read the files needed for the requested task and reuse prior reads of unchanged files. Keep command output focused on relevant failures. Stay within scope and avoid redundant analysis, unrelated failures or refactors, and subagents for routine implementation. If verification needs extensive environment troubleshooting, report the blocker and the outstanding check. Stop once the requested work and required verification are complete.

## Reuse over duplication

- Build UI from shared, reusable components (card, button, list item, form fields, dialogs, timers…). Before creating a component, check whether an existing one can be used or extended.
- Same on the backend: shared logic lives in `Nala.Core`, not copy-pasted across controllers.

## Deployment

- Everything must run with a single `docker compose up -d --build` on the prod host. The images are built there.
- Multi-stage Dockerfiles: SDK/node build stage → slim runtime stage.
- `web` is served by nginx, which also reverse-proxies `/api` to the `api` container, so the app has a single origin.
- The API applies EF Core migrations at startup.
- All config comes from environment variables (`.env`, never committed). Keep `.env.example` up to date whenever a variable is added.
- Postgres data lives in a named volume.
- Database backup and restore: `scripts/db-backup.sh` / `scripts/db-restore.sh`, checked by `tests/deploy/db-backup-restore.sh`. Any schema change must keep them working and the user must be told (see "Backup scripts" in `api/CLAUDE.md`).

## Specs

Specs live in `docs/specs/`. The overview (global decisions + full feature list) is loaded below:

@docs/specs/00-overview.md

- Before working on a feature, read its spec in `docs/specs/`. If it has no spec yet, write one with the user (from `_template.md`) before coding.
- When drafting or revising a spec, walk through the affected user journeys before writing build slices. Show where each journey starts, what the user sees and does, what happens automatically, and where the user ends up. Cover existing users and relevant failure or recovery paths.
- Surface product decisions the user has not made, including choices that change screens, required steps, defaults, permissions, or how existing accounts and data are handled. Group the consequential questions in spec review and give a recommendation when it helps. Record the user's decisions as acceptance criteria. Keep assumptions and proposals under Open questions until the user confirms them. A request to build a slice authorizes implementation of the agreed behavior and routine technical choices.
- Feature implementation is done when its functional acceptance criteria are covered by passing tests. Track applicable release qualification gates separately until verified.
- If implementation exposes an unresolved product decision or requires changing agreed behavior, ask the user before implementing that part. Update the spec with the agreed behavior before changing the code.
- Any new feature idea goes into the overview's feature list immediately, even as a one-liner, so nothing gets lost.
