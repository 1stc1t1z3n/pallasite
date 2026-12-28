# ADR-012 - The build refuses a blocking wait

Status: **accepted** (December 2026). The waits of point 9 of [ADR-001](ADR-001-execution-model.md) (its `await` is not covered here) and rule 2 of `CLAUDE.md`, checked by the build.

## Context

A wait on a task (`.Wait()`, `Task.WaitAll`, `Task.WaitAny`, `.Result`, `GetAwaiter().GetResult()`) on the tick's thread hangs the whole
server: what the task waits for often needs the tick to go on. Nobody had written down what refuses one, or shown that it does.

## Options

1. **The rules every project already restores**: `Microsoft.VisualStudio.Threading.Analyzers` and the analyzers of the SDK.
2. `Microsoft.CodeAnalysis.BannedApiAnalyzers`: a new dependency. It bans a member wherever it is named, so the `.Result` of a finished task
   needs an exception at each place.
3. An analyzer of our own: a project to keep up.

## Decision

Option 1. Three rules, all errors in `src/.editorconfig`, so they hold for the whole solution and not only for the tick's projects:

| Rule | Refuses |
|---|---|
| `VSTHRD002` | the wait in a method that returns no task |
| `CA1849` | the wait in an `async` method |
| `VSTHRD103` | the wait in any method that returns a task, also behind `ConfigureAwait` (it was a warning until now) |

A wait that is right:

- **The task is known to be finished**, in a method that is not `async`: `.Result` inside or after an `if` that asks the same task
  `IsCompleted...`. The rules see it and say nothing. An `if` that asks another task, or the opposite, is refused, and so is the same
  question in a `?:`. In an `async` method the way is `await`, which does not wait for a finished task.
- **Any other reason** (a start, a stop): at its line, `#pragma warning disable VSTHRD002 // <reason>` and the `restore` after it. Not for a
  project, not for a file.

`.github/scripts/check-blocking-waits.sh` runs in CI, in a job of its own (`blocking-waits`) that the check `test` waits for. It puts `blocking-waits.cs`, which has each form, in `Core`, `CorePluginAPI` and
`Libraries/Game.Server` in turn, builds, and wants exactly the marked lines refused: a rule switched off, for one project too, is a red
run. It also refuses a `#pragma` for these rules without a reason or a `restore`, and a `SuppressMessage` for them.
The rules hold in every other project through the same `.editorconfig`; the script refuses a project file (`.csproj`, `.props`,
`.targets`) of any project that names one of them, as a `NoWarn` does. The one place that sets them is `src/.editorconfig`, as errors: an
`.editorconfig` or `.globalconfig` elsewhere that names one, or that begins again with `root = true`, is refused too.

## What main has today

In the three projects no wait on the tick, and no exception to `VSTHRD002` or `CA1849`. What looks like one:

| Place | Why it stays |
|---|---|
| `Quest/Scripts/QuestPlay.cs`, two `.Result` | asked only once `IsCompletedSuccessfully` said yes; it is the tool that plays a quest, not the tick |
| `PlayerEntity`, `_dbLock.Wait(0)` | a try on a semaphore: with 0 it never waits |
| `GuildManager` (5) and `GuildWarStore` (1), `VSTHRD103` off at the line | the `Add` of EF, which touches memory only |
| `TickLoop`, `Thread.Sleep` and the timer of the system | the sleep between two ticks, on purpose |

No start and no stop waits this way: they are `async`.

## What the rules do not see

- Four rare forms: `task?.Result`, `.Result` in the initial value of a field, `task is { Result: 1 }`, and `task.Wait` handed over as a
  delegate. `main` has none. They are at the end of `blocking-waits.cs`, so a newer version of the rules that sees them says so.
- Waits that are not on a task: `SemaphoreSlim.Wait()` in a method that is not `async`, `Thread.Sleep`, `lock`, and I/O without a task.

The review looks for these. If one of the four gets in, that is the time for an analyzer of our own.
