# Contributing to Nala

Use [GitHub Issues](https://github.com/gjdass/nala/issues) to share ideas, agree on technical decisions and track progress. The maintainer chooses what to implement and when. You can work with Codex or use GitHub and your editor. Start with the [handbook](docs/README.md) for current behavior.

Use synthetic examples, including in screenshots and logs. Keep personal identifiers, family records, credentials and private addresses out of public submissions. [Report vulnerabilities privately](SECURITY.md).

## Propose a change

Search open and closed issues and active PRs. Add evidence to an existing discussion or [choose an issue template](https://github.com/gjdass/nala/issues/new/choose). Describe the problem, what happens now, the desired result and what would demonstrate success. For a bug, include minimal reproduction steps and version information.

The maintainer triages submissions into Backlog and assigns a native type and a domain label. Present the journey from entry point through actions, automatic behavior, failure and recovery. Include existing accounts and data. Resolve consequential decisions with the maintainer before slicing. Record approved criteria and decisions separately from proposals. Describe integrations in terms of MCP capabilities, permissions and behavior without naming AI products. Any new or changed data type or domain needs an explicit MCP exposure decision and rationale, including consent, readable fields and authorization checks where applicable.

Small changes can stay in one issue. Break larger changes into approved vertical sub-issues covering the necessary layers. Link blockers with GitHub dependencies. Use a checkbox for each observable acceptance criterion.

## Issue lifecycle

Keep issue bodies and comments focused on the problem, technical specification, decisions, dependencies, blockers, acceptance criteria and release conditions. Describe how to recognize success. Use assignment and native status to show progress and link the implementation PR for review.

Put verification details, including test commands, counts, results and logs, in the PR. Keep local commit hashes and routine work updates out of issues.

| Status | When to use it |
| --- | --- |
| Backlog | An idea, a problem or a proposal with open questions. |
| Todo | The maintainer has approved the specification and acceptance criteria. |
| In progress | The maintainer has asked someone to implement the issue or address feedback. |
| In review | The contributor has handed off the PR for review. |
| Done | The change has been verified on `master` and the issue closed as completed. |

## Start implementation

If you want to contribute, comment on the issue and wait for maintainer confirmation. Check the assignee, blockers and existing PRs before starting. Record who is working on it, move it to In progress and work on a branch from current `master`. Post decisions and blockers on the issue.

GitHub can change status on assignment or PR activity. Verify the status after each transition. When reopening, explain what remains and return to Backlog for reassessment.

## API test timings

Open a CI run in GitHub Actions and find **API test timings** on the run summary or in the **Summarize API test timings** step. The API job runs the suite once. The report shows cumulative seconds by area, the slowest fixtures and the slowest individual cases. Parameterized cases share a method label because arguments, logs and raw TRX files stay off the report.

Compare wall time across repeated runs of the same revision. The difference between wall time and summed case durations includes runner overhead and shared setup and teardown. Concurrent cases can overlap. An incomplete report indicates missing data, not zero cost.

Phase times overlap the case totals. Shared PostgreSQL startup and teardown cover the root fixture. Template setup migrates one database before ordinary tests clone it into isolated databases. Startup and migration tests still exercise creation from scratch. API startup covers the test factory's client creation. Both template and API startup include their own EF work. Database creation counts create commands, including clones. Migration SQL counts successful EF migration commands excluding database creation. These SQL timings cannot isolate EF client work or connection setup. Avoid adding phases together.

## Submit for review

- Follow the [shared development workflow](AGENTS.md#development-workflow) and relevant [API](api/AGENTS.md) or [web](web/AGENTS.md) instructions. For behavior changes start with a failing unit test and make the smallest change that passes. Reconcile the current handbook in the same PR. For documentation alone review the diff, links and consistency.
- Open one draft PR per executable issue directly against `master`. Update that PR for review feedback. Reference the executable issue with `Refs #N`, link any parent and explain the criteria covered, checks performed, remaining risks and operator gates. Link the PR back on the issue and move it to In review or ask the maintainer to do so.
- After merge, fetch and verify the changes on `origin/master` before checking implementation criteria on the issue and its parent. Link the merged PR as evidence, preserve other text and leave partial items unchecked. Uncheck regressions and explain why. Confirm all criteria and children before closing as completed and verifying Done. With explicit maintainer approval, record a reason for Not planned or link the canonical issue for Duplicate. Keep release evidence separate from implementation.

## Optional agent assistance

Ask Codex to help refine an idea or write a specification. When you want implementation to begin, name the issue explicitly. That request includes pushing the branch and opening or updating its draft PR unless you explicitly request local-only work. Moving an issue to Todo does not start work. The [agent instructions](AGENTS.md#development-workflow) explain when Codex needs approval to proceed.

Agents must verify issue status and approval and obtain plan approval. When running checks locally, agents may run only relevant isolated unit tests unless the maintainer explicitly requests other tests or infrastructure.

Local testing restrictions do not apply to GitHub Actions. Review CI triggers and the full PR diff before each push.

- For documentation-only PRs, including Markdown rules and templates, review the diff, links and consistency. Use `[skip ci]` on every commit and in the merge commit message.
- For PRs that change code, tests, configuration or infrastructure, run normal CI, including Docker-backed tests. This includes mixed PRs even when the latest commit only edits documentation.
