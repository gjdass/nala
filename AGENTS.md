# Nala

Open source baby tracker PWA for parents, self-hostable with Docker. It tracks a baby's feedings, sleep, diapers, growth and milestones over time. Licensed GPL-3.0.

## Stack

| Layer    | Tech                                                    | Folder |
|----------|---------------------------------------------------------|--------|
| Frontend | Angular PWA + Angular Material                          | `web/` |
| Backend  | C# / ASP.NET Core Web API                               | `api/` |
| Database | PostgreSQL via Entity Framework Core (Npgsql)           | —      |
| Deploy   | Docker Compose (`db`, `api`, `web`)                     | root   |

`web/AGENTS.md` and `api/AGENTS.md` hold the layer-specific rules. Read them when working in those folders.

## Repository layout

```
docker-compose.yml     # prod stack: db + api + web
.env.example           # every variable compose needs, with safe placeholder values
web/                   # Angular app (own Dockerfile)
api/                   # .NET solution (own Dockerfile)
scripts/               # operator scripts (database backup/restore)
tests/deploy/          # deployment checks
```

Operator deployment checks live in `tests/deploy/` and require a separate request to run.

## Development workflow

Use test-driven development for features and bug fixes.

1. Write a meaningful unit test for the expected behavior or bug. Run it and confirm it fails for the expected reason.
2. Implement the minimum change to make it pass. Run the affected tests as you iterate and refactor as needed.
3. Reconcile current documentation and verify the final change using the gate below. Follow the shared slice workflow through handoff.

### Implementation verification

- Agents add and run only relevant unit tests during implementation. Use in-process fakes or mocks for external dependencies. Verify that the runner and its setup hooks can execute without starting infrastructure.
- Run the affected unit tests once on the final change. Reuse passing results for unchanged inputs. If a unit test cannot run independently, report that limitation and finish the available checks.
- Run integration, end-to-end, live connector or deployment tests only when the user explicitly requests the specific work. The same rule applies to starting containers, databases, test servers, browsers or tunnels and to running Docker builds, staging deployments, or upgrade, rollback or backup/restore rehearsals. Issues, migration work and slice approval do not authorize these activities.
- For migrations, review the schema change and backup scripts according to the [API conventions](api/AGENTS.md#conventions).
- For documentation-only work, review the diff for correctness and consistency.

### Release qualification

When a release needs operator confirmation, the issue records the condition it places on activation or cutover. The implementation slice can finish while that confirmation is pending. Agents handle release qualification only on a separate explicit request from the user. Record results only when supported by evidence.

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
- Database backup and restore use `scripts/db-backup.sh` and `scripts/db-restore.sh`. Review both scripts when changing the schema and tell the user what the review found (see "Backup scripts" in `api/AGENTS.md`).

## Issues and Codex skills

Use the [handbook](docs/README.md) for current behavior. Read only relevant pages and affected layer instructions. Proposals, decisions, criteria and pending operator gates belong in [issues](https://github.com/gjdass/nala/issues). The [project](https://github.com/users/gjdass/projects/1) owns queue state. Never load historical specs by default.

Invoke the repository skills explicitly with `$spec`, `$next` or `$slice`. Edit the canonical files in `.agents/skills/`. If discovery is unavailable, read the linked instructions directly. When a document uses an `@path` reference, open the referenced file if your tooling does not load it automatically.

- [Spec](.agents/skills/spec/SKILL.md) turns a proposal into approved criteria and, where needed, linked slices.
- [Next](.agents/skills/next/SKILL.md) checks the queue and claims one eligible issue.
- [Slice](.agents/skills/slice/SKILL.md) plans and delivers one issue after approval.

Never read the private `.env` file. Use `.env.example` for configuration guidance. Never approve your own work or change priorities. Report missing permissions and unresolved decisions. Use synthetic examples only. Never publish family data, personal identifiers, private infrastructure details or credentials. [Report vulnerabilities privately](https://github.com/gjdass/nala/security/advisories/new).
