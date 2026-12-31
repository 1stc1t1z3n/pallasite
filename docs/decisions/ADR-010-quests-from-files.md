# ADR-010 - Quests from files

Status: **replaced** by [ADR-011](ADR-011-quest-language.md) (December 2026; proposed in PR 295). Page: [quests-from-files.md](../design/quests/quests-from-files.md).

What replaced it: a quest is a script, `<id>.quest`. The JSON definitions, their parser, their step kinds and the class that ran them are deleted, and a realm that still has a `<id>.quest.json` is told so at the start, which stops.
Points 3 to 7 hold for the scripts as they are, but for two things: a payment has a name of its own instead of its step's (`paid_<name>`), and a quest is switched off by `Game:Quests:Off` only, no longer by `"enabled": false`.

## Context

Every quest is a C# class. The owner wants to add quests without a build, and a script (the owner's tool) writes the files for him, so the format is also a limit on what a file may give.

## Decision

1. A quest is a definition `content/quests/<id>.quest.json` beside its texts; the realm's file of the same id replaces the shipped one; a fault stops the start with every fault at once (no fallback to the shipped file).
2. **One class runs a definition.** The step kinds are behind an internal `IStepKind`; a plugin may add one through a public interface. Definitions are compiled once into shared lookups (NPC to quests, monster to steps); an event allocates nothing.
3. The saved state keeps its shape (a name and flags): the name is a step id, the flags are named by the step's `flag`. Reserved: `""`, `done`, `rest` and the ids that begin with `paid_`. A `daily` quest saves `rest` and a `day`, never `done`. The format has a number.
4. The state and the flags of a step always change together, in one write unit (one change, never the new name without its flags).
5. What gives is limited by options with safe defaults; each step that pays has a saved mark `paid_<step>` (a step already left counts as paid) checked in the write unit that pays. Files are read from the quests' folder only, with limits, and never fetch a `$ref`.
6. Loaded at the start only. `--check-quests` runs against the whole folder, without database and keys; it reports every fault at once, in the shared shape of the content checks, and `"enabled": false` is a field like the others: the file that says it must be right too.
7. Texts mark what is important by meaning (`{item:70038}`) from a closed table with an escape, never by colour; the client draws it, or gets the plain name. What the window shows of the asked and the prizes is built from the compiled reward that pays.

## Consequences

- The C# quests move over one by one with their E2E tests unchanged and a test that loads every state the class saved.
- No scripting language: what needs a loop or a state of its own stays code. *Changed by [ADR-011](ADR-011-quest-language.md): quests are written in a small language, still with no loops, and
  these JSON files are retired once the quests have moved to it.*
- The quest script is a client of the check; the files are the truth.
- Limits of what a file may give are per reward and per quest and hard; the sum of the daily quests is a warning of the check.
