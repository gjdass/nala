---
name: spec
description: Develop a Nala proposal with the maintainer before implementation
---

Follow the [shared instructions](../../../AGENTS.md). Use the requested issue or idea. Search open and closed issues and active PRs for overlap first. Read the relevant current docs and inspect implementation where they disagree. Reuse an issue where possible. With publishing authority, use `gh issue create` or `gh issue edit`, add it via `gh project item-add 1 --owner gjdass --url URL`, and verify Backlog or Specification using the [queue procedure](../next/SKILL.md). Otherwise present a draft. Preserve existing discussion and never post private details.

1. Record objective, current and target behavior, scope and exclusions. Before slicing, walk each affected journey from entry point through screens, actions, automatic effects and end state. Cover existing users and data, defaults, roles, failure and recovery.
2. Group material questions, explain tradeoffs and recommend choices where useful. Keep assumptions separate. Keep product specifications client-neutral. Describe MCP capabilities and authorization without naming AI products. For every new or changed domain or data type, ask whether MCP should expose it and why. For exposure, specify fields, schemas, family consent, authorization and tests. Link deferred work explicitly.
3. Ask the maintainer to resolve decisions. Translate answers into observable acceptance criteria. Include dependencies, unit verification, living docs affected and separate operator conditions. Record approval evidence and scope on the issue. Never infer approval from old notes or silence.
4. After journey review propose small vertical increments through DB, API and UI as relevant. Map each to criteria. Wait for approval of the breakdown. Keep small work in one issue. For substantial work use native children and blockers. With numeric database IDs from `gh api repos/gjdass/nala/issues/N --jq .id`, POST via `gh api repos/gjdass/nala/issues/PARENT/sub_issues -F sub_issue_id=ID` and `gh api repos/gjdass/nala/issues/DEPENDENT/dependencies/blocked_by -F issue_id=BLOCKER_ID`. Verify both relationships and project membership.
5. Leave prioritization, Order and Ready approval to the maintainer. Report missing access and unsettled decisions. Stop before implementation.
