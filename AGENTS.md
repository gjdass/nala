# Nala contributor instructions

Read and follow [CLAUDE.md](CLAUDE.md) before working in this repository. It contains the shared project instructions and points to the API and web instructions.

Agents run unit tests only. Run any other tests or start infrastructure only when the user explicitly requests that specific work. An issue, migration or slice approval does not authorize it.

When a document uses an `@path` reference, open the referenced file if your tooling does not load it automatically.

Use the [shared skills](CLAUDE.md#issues-and-shared-skills) for specification, queue selection and implementation. Edit each skill only at its canonical source.
