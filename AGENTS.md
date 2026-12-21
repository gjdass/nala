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

Use the [handbook](docs/README.md) for current behavior and [GitHub Issues](https://github.com/gjdass/nala/issues) for ideas, agreed specifications and progress. Follow the [issue lifecycle](CONTRIBUTING.md#issue-lifecycle). Read only relevant pages, issues and layer instructions. Open referenced `@path` files if needed. Never load historical specs by default.

### Starting work

- The maintainer chooses the issue. Start or resume implementation only when asked to work on that specific issue. A request to discuss or specify a change authorizes only that work. If the target is unclear, ask which issue to work on.
- Use GitHub CLI or API to check the requested issue, its approved scope, assignees, relevant parent, dependencies and active PRs. If blocked or already claimed by someone else, report the conflict and wait for direction.
- When implementation is authorized, confirm assignment and move the issue to In progress. Verify the assignee and native status after changes. Use assignment and native status for routine progress. Record decisions and blockers on the issue. Stop on conflicts or partial updates.
- Keep issue bodies and comments focused on the technical specification, acceptance criteria, dependencies, decisions, blockers, release conditions and PR link. Put test commands, counts, results, logs and verification details in the PR. Keep local commit hashes and work logs out of issues.

### Specifying changes

- Search existing issues and PRs before creating anything. Draft locally unless authorized to publish. Keep proposals in Backlog. Describe current and target behavior, scope, exclusions and dependencies.
- Before slicing, walk through each affected journey from entry point to outcome, including screens, automatic actions, existing accounts and data, failures and recovery. Group consequential questions for the maintainer. Record confirmed decisions as observable acceptance criteria and keep proposals separate.
- For every new or changed domain or data type, record whether MCP should expose it and why. Keep specifications client-neutral. Define readable fields, schemas, consent, authorization and tests for approved exposure. Link deferred work.
- Include verification, documentation impact and separate operator gates. Keep small changes in one issue. For larger work, propose vertical slices mapped to criteria. Obtain approval before creating native sub-issues and dependencies. Record the agreed technical decisions and maintainer approval of the specification and acceptance criteria before moving the issue to Todo.

### Implementing changes

- Every PR must target `master` directly. Never stack PRs. Wait for prerequisite PRs to merge and verify their changes on `origin/master` before starting dependent work.
- Start from a clean topic branch based on current `master` or resume the existing branch. Preserve unrelated work. Present a read-only plan covering criteria, tests, affected layers, reuse, schema and backup impact, dependencies, MCP and release gates. Wait for explicit plan approval before editing.
- For features and fixes, write a meaningful unit test and confirm the expected failure. Implement the minimum change, run targeted unit tests and refactor. Decide routine technical details only. Pause for material decisions or changes in scope and update the issue with the agreed behavior before proceeding.
- Reconcile current documentation in the same PR. Replace contradictory guidance and link the canonical contract.

### Implementation verification

The following test and infrastructure restrictions apply to checks agents run locally. The configured GitHub Actions workflow, including Docker-backed tests, needs no separate approval.

- Agents add and run only relevant unit tests during implementation. Use in-process fakes or mocks for external dependencies. Verify that the runner and its setup hooks can execute without starting infrastructure.
- Default to database-free tests. Mock or fake repositories and external services at existing interfaces. For .NET, follow the [NUnit fixture rules](api/AGENTS.md#tests). Use a real database only when the behavior depends on persistence or provider semantics. Reuse the shared test database and reset helpers to keep CI fast. Justify any isolated database by the behavior it protects.
- Run the affected unit tests once on the final change. Reuse passing results for unchanged inputs. If a unit test cannot run independently, report that limitation and finish the available checks.
- Run integration, end-to-end, live connector or deployment tests only when the user explicitly requests the specific work. The same rule applies to starting containers, databases, test servers, browsers or tunnels and to running Docker builds, staging deployments, or upgrade, rollback or backup/restore rehearsals. Issues, migration work and slice approval do not authorize these activities.
- For migrations, review the schema change and backup scripts according to the [API conventions](api/AGENTS.md#conventions).
- For documentation-only work, review the diff, links and consistency only.

### Completion

A maintainer request to implement a specific issue includes pushing the topic branch and opening one draft PR for that issue unless the maintainer explicitly requests local-only work. Preserve this scope across session handoffs. For review feedback, update the existing PR.

1. Commit on the topic branch. For local-only work, report the handoff in chat and leave the issue In progress.
2. Check CI triggers and the full PR diff before each push. For documentation-only PRs, including Markdown rules and templates, use `[skip ci]` on every commit and in the merge commit message. Run normal CI whenever the PR includes code, tests, configuration or infrastructure changes, even if the latest commit only edits documentation.
3. Push and open or update the draft PR against `master`. Include `Refs #N`, link any parent and map acceptance criteria to verification results, skipped checks, risks and outstanding gates in the PR.
4. Verify the base on GitHub. Link the PR in the executable issue, then set and verify its native In review status. Stop after one slice.

After merge, fetch `origin/master` and verify the intended changes there before checking implementation criteria on the issue or its parent. Link the merged PR as evidence. Preserve unrelated text, leave partial criteria unchecked and uncheck regressions with a reason.

Verify completion before closing and confirm the closed state and Done status afterward. Any other disposition requires explicit maintainer approval. Check all children before resolving a parent. Record the reason for approved Not planned or Duplicate outcomes and link the canonical issue for duplicates.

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
