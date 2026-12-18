# Historical documentation reconciliation

The maintainer approved this mapping for [migration #25](https://github.com/gjdass/nala/issues/25). Use the [handbook](README.md) for current behavior. To interpret a numbered reference in a source or test comment, match its number to the filename below. The [original files](https://github.com/gjdass/nala/tree/dab92492e82b6d36f10a04f5a140c7b0ca4615c5/docs/specs) remain available in Git history.

| Original | Disposition |
| --- | --- |
| 00-overview.md | [Handbook](README.md) replaces the global feature list. The [issue queue](../CONTRIBUTING.md#issue-queue) determines execution order. Unbuilt ideas below. |
| 01-project-skeleton.md | [Application](architecture/application.md), layer instructions and [deployment](../README.md#deploy-with-docker-compose). Historical build steps superseded. |
| 02-auth.md | [Accounts](product/accounts.md) and [session boundary](architecture/application.md). Local passwords remain. |
| 03-family-baby.md | [Membership and invitations](product/accounts.md). Existing accounts can accept either invitation kind. Instance role gives no family access. |
| 04-app-layout.md | [Logging and sync](product/logging.md) and [Material conventions](../web/AGENTS.md#design-and-theming). Shared History supersedes separate section pages. |
| 05-feed.md | [Logging](product/logging.md). Independent per-side segments remain distinct from single timers. |
| 06-sleep.md | [Logging](product/logging.md). Restart decision below. |
| 07-diaper.md | [Logging](product/logging.md). Independent toggles and conditional details. |
| 08-pump.md | [Logging](product/logging.md). One timer and two optional volumes. |
| 09-health.md | [Logging](product/logging.md). Health replaces medication-only terminology. |
| 10-growth.md | [Logging](product/logging.md) and [charts](product/reporting.md). Raw entries and chart references coexist. |
| 11-history.md | [Reporting](product/reporting.md). Unified filters include custom dates. |
| 12-trends.md | [Reporting](product/reporting.md). WHO references supersede the earlier blanket percentile exclusion. |
| 17-auth-mcp.md | [Delegated reads](architecture/mcp.md). Current issuer is Nala. |
| 18-authentik-sign-in.md | [Pilot](../README.md#authentik-sign-in-pilot) and [identity](architecture/application.md) shipped in [PR #22](https://github.com/gjdass/nala/pull/22). Issuer migration remains separate in [#37](https://github.com/gjdass/nala/issues/37). |
| _template.md | [Issue templates](../.github/ISSUE_TEMPLATE) replace new numbered specs. |

## Findings at migration time

- [#5](https://github.com/gjdass/nala/issues/5) describes current [single-timer restart behavior](../api/Nala.Core/Entries/EntryTimer.cs). Decide whether to preserve the original start or resume the edited elapsed time. Specify stopped Sleep and Pump examples, running edits and queued restarts before any change. Keep per-side feeds independent.
- [#9](https://github.com/gjdass/nala/issues/9) was closed as completed by the maintainer. Growth Trends includes WHO bands and the toggle (`13cc6e2`, `691b6e8`). No replacement issue.
- Overview ideas 13–16 have no standalone specs. Review [sleep pattern](https://github.com/gjdass/nala/issues/33), [foods tried](https://github.com/gjdass/nala/issues/34), [admin handover](https://github.com/gjdass/nala/issues/35) and [corrected age](https://github.com/gjdass/nala/issues/36) before slicing. No priority inferred.
- [#37](https://github.com/gjdass/nala/issues/37) retains compatibility, revocation and rollback gates. Deployed provider support and live clients are unverified. Keep password retirement and sole-admin replacement outside the pilot pending independent recovery decisions. Wider rollout still needs the operator checks in the pilot guide.

The review against `364620b` used [registration cases](../api/Nala.Tests/Api/RegisterEndpointTests.cs), [grant lifecycle cases](../api/Nala.Tests/Api/McpGrantLifecycleTests.cs), [pilot settings](../api/Nala.Api/Auth/AuthentikOptions.cs) and [MCP configuration](../api/Nala.Api/Integrations/McpOptions.cs). The earlier implementation checklists are complete through 12 and 17. This review does not establish deployment readiness.
