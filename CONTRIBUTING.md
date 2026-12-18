# Contributing to Nala

We encourage using Codex. Nala is set up so an agent can independently find eligible work, prepare a plan and carry an approved change through verification and review. Maintainers decide scope, priority and acceptance criteria. You can also contribute entirely through GitHub and your editor. Start with the [handbook](docs/README.md) for current behavior and the [development project](https://github.com/users/gjdass/projects/1) for queued work. Use synthetic examples, including in screenshots and logs. Keep personal identifiers, family records, credentials and private addresses out of public submissions. [Report vulnerabilities privately](SECURITY.md).

## Propose a change

Search open and closed issues and active PRs. Add evidence to an existing discussion or [choose an issue template](https://github.com/gjdass/nala/issues/new/choose). Describe the problem, what happens now, the desired result and what would demonstrate success. For a bug, include minimal reproduction steps and version information.

The maintainer triages submissions into Backlog or Specification and assigns a native type and domain. Present the journey from entry point through actions, automatic behavior, failure and recovery. Include existing accounts and data. Resolve consequential decisions with the maintainer before slicing. Record approved criteria and decisions separately from proposals. Describe integrations in terms of MCP capabilities, permissions and behavior without naming AI products. Any new or changed data type or domain needs an explicit MCP exposure decision and rationale, including consent, readable fields and authorization checks where applicable.

Small changes can stay in one issue. Break larger changes into approved vertical sub-issues covering the necessary layers. Link blockers with GitHub dependencies. Only the maintainer approves Ready, priority (P0–P3) and numeric Order.

## Claim one issue

Look for good first issue or help wanted labels. Check existing claims and open PRs first. Resume your own active work where appropriate. Otherwise choose an unassigned, approved Ready issue with no unresolved blockers. Choose a child when a parent has slices. Dependencies take precedence. Sort by Priority from P0 to P3, then increasing Order, then lower issue number. Ask the maintainer about missing ranks or proposed changes in scope or order.

Comment on the issue to request assignment. Wait for confirmation before starting. The maintainer or authorized contributor assigns the issue and moves it to In progress. Post blockers, progress and decisions there. Work on a branch from current `master` in your fork or the repository.

## Submit for review

- Follow the [shared development workflow](AGENTS.md#development-workflow) and relevant [API](api/AGENTS.md) or [web](web/AGENTS.md) instructions. For behavior changes start with a failing unit test and make the smallest change that passes. Reconcile the current handbook in the same PR. For documentation alone review the diff, links and consistency.
- Open a draft PR against `master`. Reference the executable issue with `Refs #N`, link any parent and explain the criteria covered, checks performed, remaining risks and operator gates. Link the PR back on the issue and move it to Review or ask the maintainer to do so.
- After integration, verify the criteria before closing the issue and marking Done. Close a parent only after accounting for its children. Other dispositions require explicit approval. Record a reason for cancellations and a canonical link for duplicates, then archive those project items. Keep release evidence separate from implementation.

## Optional agent assistance

Ask Codex in plain language. For example, “Help me specify this feature,” “Which issue is ready next?” or “Plan the implementation of issue #N.” The [agent instructions](AGENTS.md#development-workflow) explain when Codex needs approval to proceed.

Agents must verify project status, obtain plan approval and run only relevant isolated unit tests. No other tests or infrastructure without a separate explicit request for the specific work. Review CI triggers before publishing. The repository PR workflow includes Docker-backed tests. Documentation-only migration commits use `[skip ci]`.
