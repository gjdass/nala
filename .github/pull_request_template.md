## Issue and scope
Open one PR per executable issue against `master`. Use `Refs #N` for that issue, link its parent if applicable, describe the change and flag any decision still needed. Use synthetic examples only. Exclude personal data, secrets and private infrastructure details. Report vulnerabilities privately.

## Acceptance and verification
Map criteria to evidence here. Keep test results in this PR. Link it from the issue and move the issue to In review. Check implementation criteria on the issue and parent only after verifying merged changes on `origin/master`. State what was checked, what was skipped and any pending operator conditions. For local verification, agents run relevant unit tests only unless explicitly asked for a specific additional check. Local test limits do not apply to GitHub Actions.

For documentation-only PRs, review the diff, links and consistency and use `[skip ci]` on each commit and at merge. Run normal CI if any part of the PR changes code, tests, configuration or infrastructure.

## Documentation and MCP
Link updated current documentation or explain why it is unchanged. For changed data or domains, link the exposure decision and authorization review.
