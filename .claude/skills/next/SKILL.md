---
name: next
description: Verify the Nala development queue and select or resume one issue
disable-model-invocation: true
---

Follow the [shared instructions](../../../CLAUDE.md). Use GitHub CLI against gjdass/nala. Selection alone is read-only. Claim only when asked to take work.

## Verify the queue

- Check `gh auth status` without printing secrets. Require repository read and Projects read access, plus issue and project write access for updates. Inspect `gh project view 1 --owner gjdass --format json`, `gh project field-list 1 --owner gjdass --format json` and `gh project item-list 1 --owner gjdass --limit 200 --format json`. Verify Nala — Development, schema, repository, item IDs and completeness against total counts. Increase limits or paginate with GraphQL as needed. Never rely on visual sorting.
- Inspect active PRs with `gh pr list --state open --limit 200 --json number,title,body,headRefName,closingIssuesReferences` and check relevant branches and issue timelines. For candidates use `gh issue view N --comments` and `gh api --paginate repos/gjdass/nala/issues/N/sub_issues` and `gh api --paginate repos/gjdass/nala/issues/N/dependencies/blocked_by`. Check parent scope, inherited blockers, assignees, issue state, approval evidence and current progress.
- If access, completeness, queue state, approval or ranking cannot be verified, stop and report the exact gap. Never infer Ready from labels. A missing rank on a Ready candidate requires maintainer input.

## Select and claim

Resume your own verified, approved In progress issue when appropriate. Reuse the branch and PR. Avoid other claims, ongoing reviews and duplicate work. Otherwise consider only open, approved, unclaimed Ready issues with executable criteria and no unresolved dependencies. Skip tracking parents with slices. Check blocker outcomes, including cancelled work. Dependencies override priority. Sort by P0 through P3, numeric Order ascending, then lower issue number. Never reprioritize or bypass blockers. If none qualify, report that and stop.

Recheck immediately before claiming. With authorization, assign via `gh issue edit N --add-assignee @me` and set In progress. Re-read both. On races, partial writes or unexpected automation stop and report the actual state. Identify the chosen issue and reason. Continue to [slice](../slice/SKILL.md) only when requested.

## Status updates

Resolve current project, item, Status field and option IDs from the queries above. Use `gh project item-edit --id ITEM --project-id PROJECT --field-id STATUS --single-select-option-id OPTION` and verify the result. Report blockers on the issue with the decision needed, remaining criteria and relevant PR. Retain a blocked claim unless the maintainer directs reassignment. Use native dependencies for blocking issues. Never promote work to Ready yourself.
