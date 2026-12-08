# Nala — overview

Source of truth for global decisions and the full feature list. Feature details live in one spec file per feature (see `_template.md`), written just before the feature is built.

## Vision

Self-hosted baby tracker PWA for parents: log a baby's feedings, sleep, diapers, growth and more, quickly and one-handed, and look back at the history.

## Global decisions

These change the data model or architecture. Changing one later means updating this section first.

- **Offline:** offline logging queue. Entries created without a network are queued on the device and sent when back online. Reading history needs the network. The PWA caches the app shell. Implication: entries get a client-generated UUID so re-sending a queued entry is idempotent.
- **Accounts & sharing:** one account per caregiver. **One instance hosts several families**, fully isolated: nobody reaches another family's data, the instance admin included. A person can belong to several families (one membership per family). Each family has exactly one **family admin**, the person who created it, with no handover; members have the same rights except destructive family actions (renaming the family, deleting a baby, removing a member), which only the family admin can do. Babies belong to a family; entries reach their family through their baby. Every entry records who logged it; deleting an account never changes the entries it logged, except that a family admin deleting their account deletes the families they administer, with all their data.
- **Registration on a self-hosted instance:** the first account created becomes the **instance admin** and the admin of the first family. After that, public sign-up is closed. The instance admin creates families by sending new-family invitations: whoever accepts one creates a family and becomes its admin. People join a family through invitation links sent by any of its members; an existing account can accept them too. The instance admin manages accounts only (list, reset links), sees no family data and can't delete their account. There is no account disable.
- **Multiple babies:** a family has one or more babies. The app shows one selected baby at a time, with a quick switcher across all the user's families.
- **Time zones:** all times stored in UTC; each device displays them in its own local time zone.
- **Units:** metric only (ml, g/kg, cm).
- **Languages:** English and French at launch. Angular i18n from day one: no user-facing string is hard-coded outside translation files.
- **No photos and no reminders/notifications** anywhere in the app.
- **Activity model:** each activity type (feed, sleep, diaper…) is fully separate: its own entity, table and API endpoints, no shared base table. Because of the decisions above, every type still carries a client-generated UUID, the baby, who logged it and UTC timestamps. A combined timeline, if wanted later, has to aggregate across types explicitly.

## Features

Status: `idea` → `specified` → `in progress` → `done`. A feature moves to `specified` once its spec file exists and is agreed.

| # | Feature | Spec | Status | Notes |
|---|---------|------|--------|-------|
| 01 | Project skeleton (solution, Angular PWA, Docker Compose, test setups) | [01-project-skeleton.md](01-project-skeleton.md) | done | |
| 02 | Authentication (login, register, sessions) | [02-auth.md](02-auth.md) | done | Multi-family: setup creates the first family, invitations accepted by existing accounts, instance admin (new-family invitations, accounts, reset links; no disable), a family admin's account deletion deletes their families. |
| 03 | Family & baby profile | [03-family-baby.md](03-family-baby.md) | done | Multi-family: families, memberships, family admin, family isolation (404 across families everywhere), switcher across families. Its slices 8–17 built 02's multi-family changes too. |
| 04 | App layout & section pattern (home cards, entry sheet, mini-bar, bottom navigation, timers) | [04-app-layout.md](04-app-layout.md) | done | Shared by every section: app shell, section pattern, entry API conventions, offline queue, timers, live sync and refresh on return (the reload signal), no zoom and portrait-only phones. |
| 05 | Feed | [05-feed.md](05-feed.md) | done | **Hard requirement:** breast feeding has two independent per-side timers (left/right), side by side in the Breastfeed sheet. A single timer with a "side" field is not acceptable. |
| 06 | Sleep | [06-sleep.md](06-sleep.md) | done | One kind, single Start/Stop timer, start/end times, notes. |
| 07 | Diaper | [07-diaper.md](07-diaper.md) | done | Time, Wet and Dirty as two independent toggles (neither = dry), diaper-rash toggle, notes; a dirty diaper has optional colour and consistency. No timer. |
| 08 | Pump | [08-pump.md](08-pump.md) | done | **Hard requirement:** pumping sessions with volume and history. One Start/Stop timer (like Sleep), Left ml and Right ml, notes. |
| 09 | Health | [09-health.md](09-health.md) | done | Built as Medication, then renamed Health. Medicine name (recent names as chips), optional dose, optional temperature °C; at least a name or a temperature. Never gives dose advice nor interprets temperatures. |
| 10 | Growth | [10-growth.md](10-growth.md) | done | **Hard requirement:** simple measurement entries over time — weight, length, head circumference, milestones. Raw logging only on home (growth curves and their WHO percentile bands live in Trends, 12). Birth measurements (03) are the starting point of the growth history. |
| 11 | History (all sections) | [11-history.md](11-history.md) | done | The bottom bar's History destination: every selected section's entries together, newest first, filtered by time window (24 h / 7 days / 30 days, or custom start and end dates defaulting to the last 90 days) and sections, remembered per device. Replaces the per-section history pages: a card's All activities opens it for that section. |
| 12 | Trends | [12-trends.md](12-trends.md) | done | The bottom bar's Trends destination: one section at a time (Feed, Sleep, Diaper, Pump, Growth; no Health), metric cards with daily / weekly / monthly charts over a preset range with period navigation. Statistics and charts live only here. Growth's curves can show the WHO percentile bands (a Percentiles chip, on by default). |
| 13 | Sleep pattern chart | — | idea | In Trends: one row per day, sleep blocks across the 24 hours, to see a rhythm forming. |
| 14 | Foods tried | — | idea | In Trends or Feed: the solids foods introduced, with their reactions (allergic reactions flagged). |
| 15 | Family admin handover | — | idea | Let a family admin pass the role to another member (today the role never changes, and deleting the admin's account deletes the family). |
| 16 | Corrected age for premature babies | — | idea | An optional due date on the baby profile, so Trends' growth percentiles (12) use the corrected age. Today they use the age since birth, which reads low for a premature baby. |
| 17 | Authentication modernization and read-only MCP | [17-auth-mcp.md](17-auth-mcp.md) | in progress | Bounded history and five trend categories are verified. The [release gates](17-auth-mcp.md#release-qualification) track the remaining live connector and installed-PWA checks. |
| 18 | Authentik sign-in for the Nala app | [18-authentik-sign-in.md](18-authentik-sign-in.md) | in progress | Opt-in app sign-in and recovery are implemented. [App activation and MCP issuer cutover](18-authentik-sign-in.md#release-qualification) have separate release gates. |

## Build plan

Specs are numbered in build order: build 01, then 02, and so on. If the order of the remaining sections changes, renumber them before building. Each spec is split into **vertical slices** (small end-to-end increments: DB → API → UI), listed in a "Build slices" section of the spec and approved before the first one is built. Each slice goes red → green → commit on `master`. To build the next slice, use `/slice <spec number>` in Claude Code or mention the `$slice` skill with the spec number in Codex.

Spec status tracks implementation. Use the [shared development workflow](../../CLAUDE.md#development-workflow) and record any pending release gates in the feature spec.

When a spec is done, keep it describing the app as it is, not how it got there: fold every change into its Decisions and Acceptance criteria (rewrite or remove what changed, never append a contradicting paragraph) and collapse its Build slices to one line pointing at the commits (`git log --grep "Spec NN slice"`). Rules shared by several sections go into spec 04, not into each section spec.

Spec each remaining feature before building it.

When a feature adds a section or a data type, its spec must answer **Should MCP expose this data?** Record the decision and rationale. If yes, include the tool contract, authorization behavior and acceptance criteria in the feature's build slices. If exposure is deferred, track it as a follow-up in this overview. See [17 — Authentication modernization and read-only MCP](17-auth-mcp.md).
