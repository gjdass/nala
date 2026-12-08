---
name: slice
description: Build the next vertical slice of a spec, test-first, and commit it
argument-hint: <spec number, e.g. 01 or 05>
disable-model-invocation: true
---

Build the next slice of a spec from `docs/specs/`. Use the spec number from the invocation (`$ARGUMENTS` in Claude Code, or the number in the message alongside `$slice` in Codex). If no single spec number is clear, ask for it.

1. **Prepare**
   - `git status` must be clean and the branch must be `master`. If not, stop and tell me.
   - Follow the root `CLAUDE.md` workflow. Read the selected feature spec, the relevant sections of referenced specs and the overview, and the `CLAUDE.md` for affected layers.

2. **Slices**
   - If the spec has no "Build slices" section yet, work in plan mode if available and stay read-only while proposing one. Each slice is a small end-to-end increment (DB → API → UI as needed), lists the acceptance criteria it covers, and is ordered so each builds on the previous. Wait for approval. Once approved, add the section to the spec as a checklist and commit it ("Add build slices to spec NN").
   - Pick the first unchecked slice.

3. **Plan the slice — wait for approval**
   - Use plan mode if available and stay read-only while presenting the slice plan. Include the following:
     - the slice and the acceptance criteria it covers;
     - behavior that needs new tests or has existing coverage, and the final verification checks;
     - the files you will create or change, per layer;
     - shared components and Core services reused, and new ones created;
     - database changes (entities, migration);
     - new dependencies (packages) and why;
     - anything the spec doesn't settle, as questions.
   - Identify any release gates that remain pending. Approval of the implementation plan covers only the checks in its approved scope.
   - Do not write or change any file until I approve the plan. If I ask for changes, revise and present it again.

4. **Red**
   - Add targeted tests for new behavior or missing coverage. Run them using the layer's commands and confirm the expected failure.

5. **Green**
   - Implement the minimum to make them pass, following the approved plan (tell me if you have to deviate from it), reusing existing shared components and Core services before creating new ones. Follow the Material 3 mapping in `docs/specs/04-app-layout.md`; no hard-coded colours.
   - Use targeted runs while iterating and follow the final gate in the root `CLAUDE.md`.

6. **Update the spec**
   - Tick the functional criteria now covered by passing tests. Tick the implementation slice once its required checks pass. Record pending release gates and any evidence from separately authorized qualification.
   - Set the spec's implementation status (and its row in the overview) to `in progress`, or `done` when implementation is complete. Keep release gate status visible.
   - If anything was decided or changed during the slice, update the spec to match — never leave the spec and the code disagreeing. Rewrite or remove the text that changed (in this spec and in any other spec it contradicts) instead of appending a new paragraph; a rule shared by several sections goes into spec 04.
   - When the spec becomes `done`, collapse its Build slices to one line: `Built in N slices, all done; each is a commit "Spec NN slice N: …" (git log --grep "Spec NN slice").`

7. **Commit**
   - Commit on `master` with a message naming the spec and the slice. Do not push.

8. **Stop.** Report what was built, the test results, and anything unclear or deferred. Do not start the next slice.

If the spec is ambiguous or silent on something that matters, ask me instead of inventing behaviour.
