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

Use the [handbook](docs/README.md) for current behavior, [issues](https://github.com/gjdass/nala/issues) for proposals and decisions, and the [issue queue rules](CONTRIBUTING.md#issue-queue) for status and rank. Read only relevant pages, issues and layer instructions. Open referenced `@path` files if needed. Never load historical specs by default.

### Selecting work

- Use GitHub CLI or API to verify native issue status, approval, assignees, parent scope, dependencies and active PRs. Check all pages. If permissions, rank or state are unclear, stop and report the gap. Never infer approval or reprioritize.
- Resume your own approved In progress work when appropriate. Otherwise select one open, approved, unclaimed Todo issue without unresolved blockers or competing PRs. Choose executable children over tracking parents. Dependencies come first, then the single P0–P3 label, numeric `Order: N` from the issue body and lower issue number. Status alone never proves approval. A named issue still requires eligibility checks.
- Selection alone is read-only. When authorized to take work, recheck availability, assign yourself and move the issue to In progress. Read back the assignee and native status after claiming. Verify status after every transition, including PR changes. Stop on conflicts or partial updates. Record progress and blockers on the issue and link blocking issues.

### Specifying changes

- Search existing issues and PRs before creating anything. Draft locally unless authorized to publish. Keep proposals in Backlog. Describe current and target behavior, scope, exclusions and dependencies.
- Before slicing, walk through each affected journey from entry point to outcome, including screens, automatic actions, existing accounts and data, failures and recovery. Group consequential questions for the maintainer. Record confirmed decisions as observable acceptance criteria and keep proposals separate.
- For every new or changed domain or data type, record whether MCP should expose it and why. Keep specifications client-neutral. Define readable fields, schemas, consent, authorization and tests for approved exposure. Link deferred work.
- Include verification, documentation impact and separate operator gates. Keep small changes in one issue. For larger work, propose vertical slices mapped to criteria. Obtain approval before creating native sub-issues and dependencies. Record maintainer approval of criteria and rank before moving executable work to Todo.

### Implementing changes

- Every PR must target `master` directly. Never stack PRs. Wait for prerequisite PRs to merge and verify their changes on `origin/master` before starting dependent work.
- Start from a clean topic branch based on current `master` or resume the existing branch. Preserve unrelated work. Present a read-only plan covering criteria, tests, affected layers, reuse, schema and backup impact, dependencies, MCP and release gates. Wait for explicit plan approval before editing.
- For features and fixes, write a meaningful unit test and confirm the expected failure. Implement the minimum change, run targeted unit tests and refactor. Decide routine technical details only. Pause for material decisions or changes in scope and update the issue with the agreed behavior before proceeding.
- Reconcile current documentation in the same PR. Replace contradictory guidance and link the canonical contract.

### Implementation verification

- Agents add and run only relevant unit tests during implementation. Use in-process fakes or mocks for external dependencies. Verify that the runner and its setup hooks can execute without starting infrastructure.
- Run the affected unit tests once on the final change. Reuse passing results for unchanged inputs. If a unit test cannot run independently, report that limitation and finish the available checks.
- Run integration, end-to-end, live connector or deployment tests only when the user explicitly requests the specific work. The same rule applies to starting containers, databases, test servers, browsers or tunnels and to running Docker builds, staging deployments, or upgrade, rollback or backup/restore rehearsals. Issues, migration work and slice approval do not authorize these activities.
- For migrations, review the schema change and backup scripts according to the [API conventions](api/AGENTS.md#conventions).
- For documentation-only work, review the diff, links and consistency only.

### Completion

Commit on the topic branch. With publication authority, check CI triggers before pushing and opening or updating a draft PR. Avoid unauthorized infrastructure runs. Use `[skip ci]` for documentation-only migration commits. Before handing off, verify the PR base on GitHub is `master`. Link the PR and executable issue, reference the parent, record checks and outstanding gates, then set and verify the native In review status. Otherwise report the local handoff. Stop after one slice.

Check each verified criterion on the issue and its parent as evidence becomes available. Link the evidence and preserve unrelated text. Leave partial criteria unchecked and uncheck regressions with a reason. For implementation, first fetch `origin/master` after merge and verify the intended changes there. Verify completion before closing and confirm the closed state and Done status afterward. Any other disposition requires explicit maintainer approval. Check all children before resolving a parent. Record the reason for approved Not planned or Duplicate outcomes and link the canonical issue for duplicates.

### Release qualification

When a release needs operator confirmation, the issue records the condition it places on activation or cutover. The implementation slice can finish while that confirmation is pending. Agents handle release qualification only on a separate explicit request from the user. Record results only when supported by evidence.

### Execution boundaries

Never read the private `.env` file. Use `.env.example`. Publish only synthetic examples. Exclude personal identifiers, family data, credentials and private infrastructure details. [Report vulnerabilities privately](https://github.com/gjdass/nala/security/advisories/new).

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
