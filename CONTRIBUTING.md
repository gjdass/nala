# Contributing to Nala

We encourage using Codex. Nala is set up so an agent can independently find eligible work, prepare a plan and carry an approved change through verification and review. Maintainers decide scope, priority and acceptance criteria. You can also contribute entirely through GitHub and your editor. Start with the [handbook](docs/README.md) for current behavior and the [issue queue](https://github.com/gjdass/nala/issues). Use synthetic examples, including in screenshots and logs. Keep personal identifiers, family records, credentials and private addresses out of public submissions. [Report vulnerabilities privately](SECURITY.md).

## Propose a change

Search open and closed issues and active PRs. Add evidence to an existing discussion or [choose an issue template](https://github.com/gjdass/nala/issues/new/choose). Describe the problem, what happens now, the desired result and what would demonstrate success. For a bug, include minimal reproduction steps and version information.

The maintainer triages submissions into Backlog and assigns a native type and a domain label. Present the journey from entry point through actions, automatic behavior, failure and recovery. Include existing accounts and data. Resolve consequential decisions with the maintainer before slicing. Record approved criteria and decisions separately from proposals. Describe integrations in terms of MCP capabilities, permissions and behavior without naming AI products. Any new or changed data type or domain needs an explicit MCP exposure decision and rationale, including consent, readable fields and authorization checks where applicable.

Small changes can stay in one issue. Break larger changes into approved vertical sub-issues covering the necessary layers. Link blockers with GitHub dependencies. Use a checkbox for each observable acceptance criterion.

## Issue queue

[GitHub Issues](https://github.com/gjdass/nala/issues) is the only queue. Use the native issue status, the native type and one domain label such as `domain: Logging`. Use the assignee to show who owns the work.

| Status | When to use it |
| --- | --- |
| Backlog | New proposals, unresolved decisions and work awaiting approval or ranking. |
| Todo | The maintainer has approved the criteria and rank for execution. Record that decision on the issue. |
| In progress | Someone has claimed the work or is addressing review feedback. |
| In review | The contributor has handed off the PR for review, including a draft ready for maintainer feedback. |
| Done | The change has been verified on `master` and the issue closed as completed. |

For approved executable issues, use exactly one priority label (`P0` highest through `P3` lowest) and a separate plain line at the top of the issue body such as `Order: 12`. Only the maintainer sets or changes rank. Unranked proposals can stay in Backlog. Historical work can retain partial ranks.

GitHub can change status on assignment or PR activity. Check the resulting status after each transition. Assignment and Todo alone do not establish approval. Report conflicting updates or missing permissions to the maintainer. When reopening, explain what remains and return to Backlog for reassessment.

## Claim one issue

Look for good first issue or help wanted labels. Check all pages of issues, claims, dependencies and open PRs first. Exclude blocked issues and competing PRs. Resume your own active work where appropriate. Otherwise choose an unassigned, approved Todo issue with no unresolved blockers. Choose a child when a parent has slices. Dependencies take precedence. Sort eligible issues by priority, then increasing numeric Order, then lower issue number. For example, within P1, Order 2 precedes Order 10. Ask the maintainer about missing ranks or proposed changes in scope or order.

Comment on the issue to request assignment. Wait for confirmation before starting. The maintainer or authorized contributor assigns the issue and moves it to In progress. Post blockers, progress and decisions there. Work on a branch from current `master` in your fork or the repository.

## Submit for review

- Follow the [shared development workflow](AGENTS.md#development-workflow) and relevant [API](api/AGENTS.md) or [web](web/AGENTS.md) instructions. For behavior changes start with a failing unit test and make the smallest change that passes. Reconcile the current handbook in the same PR. For documentation alone review the diff, links and consistency.
- Open a draft PR against `master`. Reference the executable issue with `Refs #N`, link any parent and explain the criteria covered, checks performed, remaining risks and operator gates. Link the PR back on the issue and move it to In review or ask the maintainer to do so.
- Check boxes on the issue and its parent as each criterion is verified. Link evidence, preserve other text and leave partial items unchecked. Uncheck regressions and explain why. Verify merged work on `origin/master` before checking implementation criteria. Confirm all criteria and children before closing as completed and verifying Done. With explicit maintainer approval, record a reason for Not planned or link the canonical issue for Duplicate. Keep release evidence separate from implementation.

## Optional agent assistance

Ask Codex in plain language. For example, “Help me specify this feature,” “Which issue is ready next?” or “Plan the implementation of issue #N.” The [agent instructions](AGENTS.md#development-workflow) explain when Codex needs approval to proceed.

Agents must verify issue status, approval and rank, obtain plan approval and run only relevant isolated unit tests. No other tests or infrastructure without a separate explicit request for the specific work. Review CI triggers before publishing. The repository PR workflow includes Docker-backed tests. Documentation-only migration commits use `[skip ci]`.
