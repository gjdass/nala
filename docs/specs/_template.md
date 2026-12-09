# NN — Feature name

Status: idea | specified | in progress | done

<!-- Activity sections: start with "Builds on 04 — App layout: …" and describe only what differs from spec 04
     (section pattern, entry API conventions, offline queue, Timers). Never restate 04's rules. -->

## Goal

One or two sentences: what problem this solves for the parent.

## Kinds

<!-- Activity sections only: kinds of entry, their icons, sheet titles; whether + opens the kind picker; section icon. -->

| Kind | Icon | Sheet title |
|------|------|-------------|
| … | … | … |

## Decisions

Settled rules, kept up to date: when a decision changes, rewrite it here (never append a contradicting one).

- **Endpoints:** for a section, the resource, body fields, list order, not-found code and any endpoint beyond spec 04's conventions.
- **Validation codes:** the section's own codes.
- **Card highlight**, list item and sheet specifics.
- …

<!-- When adding a section or data type, answer “Should MCP expose this data?” in Decisions. Record the rationale and include any agreed MCP changes in the acceptance criteria and build slices. -->

## User stories

- As a parent, I want to … so that …

## User journeys

<!-- For each affected flow, describe the entry point, what the user sees and does,
     what happens automatically, and the result. Include how existing users transition
     and how users recover from relevant failures. Put unconfirmed product choices
     under Open questions and carry agreed behavior into the acceptance criteria. -->

## Functional acceptance criteria

Describe observable behavior and contracts. Existing tests can cover a criterion. Add failing tests first for new behavior and coverage gaps.

### Shared criteria
<!-- Activity sections: one line per shared group of spec 04 that applies. -->
- [ ] Spec 04's shared entry criteria hold for <entries>.

### …
- [ ] …

## Build slices

<!-- Added by /slice before the first one is built. Once the spec is done, collapse to:
     Built in N slices, all done; each is a commit "Spec NN slice N: …" (`git log --grep "Spec NN slice"`). -->

Each slice follows the [shared development workflow](../../CLAUDE.md#development-workflow).

- [ ] **Slice 1 — …** What it builds. Covers: …

## Implementation verification

Link to the [shared implementation checks](../../CLAUDE.md#implementation-verification). List only feature-specific contracts, fixtures or checks the slice plan needs to call out.

<!-- Add a Release qualification section only when this feature needs it. List the activation
     or cutover it blocks, the required checks, and where to record evidence or open gates.
     See ../../CLAUDE.md#release-qualification for the authorization rules. -->

## Data

What is stored: entities, fields, relations to existing data.

## UI notes

Section colour token, shared components reused or built, labels (EN / FR).

## Out of scope

What this feature deliberately does not do (global rules from the overview, e.g. no photos or notifications, need not be repeated).

## Open questions

- **Decision needed:** … **Recommendation and tradeoff:** …
