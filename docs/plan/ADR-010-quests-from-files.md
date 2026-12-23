# ADR-010 - Quests from files

Status: **proposed** (December 2026; PR 295). Page: [quests-from-files.md](../design/quests/quests-from-files.md).

## Context

Every quest is a C# class. The owner wants to add quests without a build, and the back office will have an editor that writes them, so the format is also a security boundary.

## Decision

1. A quest is a definition `content/quests/<id>.quest.json` beside its texts; the realm's file of the same id replaces the shipped one; a fault switches off only that quest (the shipped one then runs).
2. **One class runs a definition.** The step kinds are behind an internal `IStepKind`; a plugin may add one through a public interface. Definitions are compiled once into shared lookups (NPC to quests, monster to steps); an event allocates nothing.
3. The saved state keeps its shape (a name and flags): the name is a step id, the flags are named by the step's `flag`. Reserved: `""`, `done`, `rest`, `paid`. The format has a number and `--upgrade`.
4. The state and the flags of a step always change together, in one write unit (one change, never the new name without its flags).
5. What gives is limited by options with safe defaults; each quest and step has a saved mark "paid" checked in the write unit that pays. Files are read from the quests' folder only, with limits, and never fetch a `$ref`.
6. Loaded at the start only. `--check-quests` runs against the whole folder, without database and keys; `--describe` lists the limits, places and names a file may use.
7. Texts mark what is important by meaning (`{item:70038}`), never by colour; the client draws it, or gets the plain name.

## Consequences

- The C# quests move over one by one with their E2E tests unchanged and a test that loads every state the class saved.
- No scripting language: what needs a loop or a state of its own stays code.
- The editor is a client of the check and of `--describe`; it never sees JSON, but the files are the truth.
