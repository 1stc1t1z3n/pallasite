# ADR-011 - A small language for quests

Status: **accepted** by the project owner (December 2026). Page with the language, the examples and the tools: [quest-language.md](../design/quests/quest-language.md).
It replaces the two sentences "No scripting language" of [ADR-008](ADR-008-features-as-modules.md) (decision 12) and
[ADR-010](ADR-010-quests-from-files.md) (consequences). The rest of both stays.

## Context

- The project owner wants to **write** quests: scripts that are easy, free and safe. No visual editor.
- ADR-010 gave us quests from JSON files. Eight quests run that way. What it proved stays: a saved state that is a step name and flags, a check that
  reports every fault at once, limits on what a file gives, one write unit for a reward.
- What it does not give is freedom. A quest is a straight list of steps of ten fixed kinds. There is no `if`, no branch, no saved variable, no chance and
  no time limit, and each new idea is a new step kind in C#. A quest of 15 wolves needs one file of 60 lines of JSON and another of 40 texts, linked by keys.
- Three things the design of ADR-010 describes are not in the code today: the saved marks `paid_<step>`, the places by name (`Game:Quests:Places`) and the time
  limit of a step. A payment is held to once by the step name alone, which is enough for a straight list and is not enough for a script with branches.

## Options

| | A. A text language of our own | B. Lua inside the server | C. C# scripts |
|---|---|---|---|
| Reads like sentences | Yes, it only has quest words | No: functions, tables, `end`, `nil` | No |
| Freedom | What the language has words for; the rest is C# | Everything, loops included | Everything |
| Safety | A script can only say what the language has. Nothing to close | Good if we open only our own functions; the work is to keep it closed | **None**: .NET has no sandbox in the process ([Microsoft](https://learn.microsoft.com/en-us/dotnet/fundamentals/syslib-diagnostics/syslib0003): code access security is not honoured since .NET 5) |
| Endless loop | Cannot be written | Needs a count hook on every script | Cannot be stopped |
| Faults before a player meets them | All of them: names, texts in both languages, limits, rewards, steps nobody can leave | Only syntax. A wrong name is found when the line runs | Compile errors only |
| Rewards that the check can read | Yes, they are written as numbers | No, they are computed as it runs | No |
| Script edited with players in the middle | Step and variable names are declared, so the check compares them | By convention | By convention |
| Cost to build | **High** (below) | Medium: binding, closed list, dialogs over coroutines, saved state | Low |
| Cost to keep | Ours | A dependency, and its bugs in our tick | The compiler in the server's memory |

**Lua libraries for .NET, looked up in December 2026** (NuGet dates):

| Library | Licence | State | For us |
|---|---|---|---|
| [LuaCSharp](https://github.com/nuskey8/Lua-CSharp) | MIT | Active: 0.5.8, October 2026, not yet 1.0 | The one to choose if we chose Lua: pure C#, Lua 5.2, `async`, count hooks. A hook does not interrupt our own functions, and it has no strict memory limit for a script |
| [MoonSharp](https://github.com/moonsharp-devs/moonsharp) | BSD 3-clause | Stable 2.0.0 of 2016; 3.0.0 is a beta of July 2026 | Pure C#, Lua 5.2. A beta after ten years is a risk |
| [NLua](https://github.com/NLua/NLua) with KeraLua | MIT | Active: 1.7.9, May 2026 | Runs the native Lua library: a crash there ends the server, and each platform needs its binary |

## Decision

The first design rule, in the owner's words: braces are the better structure for a person; an AI will do most of the writing, and people must be able to read and change it. So a script reads without a manual,
there is one way to write each thing, and tools (a formatter, a plain summary, faults in plain words) keep it so.

1. **Option A**: `content/quests/<id>.quest`, a text file compiled at the start to a model of the engine. Lua is the second choice, and we go back to it if the
   language ever needs loops or functions that return values: at that point we would be building a worse Lua.
2. **It is a language for quests and nothing else.** Declarations, steps, goals, events, speech, `choose`, `if`, saved variables, chances, time, one
   block for everything that pays. Who speaks stands before the line, as in a play. **It has no loop, no recursion and no arithmetic beyond adding.** What walks over the world stays C#.
3. **Braces, one statement on a line, no semicolons.** Texts are written beside the line that says them, `"pt" | "en"`, or by key.
4. **It adds nothing to the format of saved state**: a step name and whole-number flags in the same tables. No migration.
5. **Nothing gives outside `finish` and `pay <name>`**, each one write unit with its saved mark. The numbers in them are literal, so the check adds them up.
6. **The longest way through every event is counted when the file is compiled** and refused above the budget. A counter while it runs is the fuse behind it.
7. **A fault stops the start, with all the faults of all the files**, as today, now with line, column and a suggestion.
8. **JSON is retired, not kept as a compiled form.** *Done.* Both were read while the quests moved, one by one, with their saved states and the assertions of their E2E tests
   unchanged. The JSON parser, its definitions, its step kinds and its runner (about 1,600 lines) are deleted, and a JSON file stops the start. Two ways to write a quest is one too many.
9. **A lasting bonus** can be written, and no realm allows one until its options name it with a highest value. **A quest's own boss** is hurt only by the player who called it and his party, and gives no loot and no experience.
10. **Every quest a player sees as a quest becomes a script**, the C# ones too: the horse's tests and training, the Soul Stone, the Biologist. A quest never exists twice: its class or its JSON file goes in the commit that adds its script. Services that
    are only built as a quest class (storage, teleporters, guild manager, marriage, dungeon prizes) stay C#. The list, the words each needs and the order: section 11 of the page.

## What a language of our own costs, honestly

- About 2,000 lines of C# (reading 700, checks 500, running 600, tools 200 and more with the formatter and the summary) and as many of tests. Less the 1,600 lines of the JSON path that go away.
- **Messages are half of the work.** A language with bad messages is worse than JSON with good ones.
- **Editor support is ours**: colours are a grammar file, and the faults come from the check command as a VS Code task. There is no completion while typing.
- **Documentation is ours**: nobody finds an answer about it on the web. The page and the shipped quests are all there is.
- **Every wish becomes a request for a new word.** That is how such languages grow into bad general ones.

It is kept small by rules that a reviewer can apply: a new word needs two quests that want it, a test, a line in the page and a way to check it at the start; a word that
is only for one quest is one action of the engine with a name (`train skill`), never a general one; no operator, type or loop is added without a new ADR.

## Consequences

- The owner writes a quest in one file, checks it in one command and plays it with no client.
- The compiler, not the author, proves that a quest ends, pays once, is written in both languages and does not leave a player stuck.
- Every shipped quest is an example of the language.
- A plugin does not add words in the first version. It writes its quest in C#, as today.
- Hot reload is possible for quests that no online player is in, and is the last piece to build. Until then a change is a restart.

## Alternatives refused

- **A friendlier data format (YAML, TOML, JSON with comments)**: shorter files, the same straight list. Conditions become text inside strings, which is a language
  without a parser that knows where the fault is.
- **Compiling the script to JSON and running that**: the model is a tree of actions; JSON of a tree of actions is a file nobody reads, and one more format with a version.
- **A parser library or generator**: the grammar is one statement on a line, decided by its first word. A hand-written parser is shorter than the binding to a library and
  gives better messages.
- **Blocks by indentation**: see the page, section 2.
