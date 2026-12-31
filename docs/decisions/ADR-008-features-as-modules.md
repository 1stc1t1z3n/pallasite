# ADR-008 - Features as modules

Status: **accepted** (December 2026). It rests on [ADR-001](ADR-001-execution-model.md) (one simulation thread) and
[ADR-003](ADR-003-write-behind.md) (writes off the tick). Content without code is in
[creating-content.md](../design/creating-content.md). How to write a feature: [features.md](../guide/guides/features.md).

## Context

- `CorePluginAPI` declared six plugin interfaces that nothing called. The loader that used them was removed in the project
  this one comes from, on 26 November 2026.
- A new feature edited the core in many places. The friends list (S2-61) changed 11 existing code files, `World.cs` among
  them; the next feature that cares about logins would change `World.cs` again.
- The interfaces of `CorePluginAPI` change almost every day. A promise that they are stable would not be kept.
- .NET has no sandbox for code in the same process. A plugin can do whatever the server can.

## Options

1. Keep adding features inside the core.
2. **Modules compiled with the server, with one entry point and a short list of events.**
3. DLLs loaded from a folder, against a stable contract.
4. A scripting language.

## Decision

1. **A feature is a class that implements `IFeature`, in a project of its own** (option 2). The executable lists it with
   `AddFeature<T>()`; no folder is searched. A listed feature is off until `Features:<id>:Enabled` is true.
2. **The core raises events and does not know who hears them.** There are three kinds, and the result never depends on the
   order of the listeners, so there are no priorities:

   | Kind | Interface | With several listeners |
   |---|---|---|
   | Fact | `IOn<T>` | everybody hears it |
   | Question | `IAsk<T>` | one refusal is enough |
   | Number | `IModify<T>` | the percentages are added, then the core limits the sum (-100 to +500) |

   The first ones: `PlayerEntered`, `PlayerLeft`, `MonsterKilled`, `LevelUp`; `TradeStart`; `ExperienceGain`,
   `ItemDropChance`. A new one arrives with the feature that needs it. **There is none for a hit, a move or a packet.**
3. **Everything runs on the tick and returns at once.** The interfaces do not return a `Task`, so a listener cannot await.
4. **A listener that throws is logged with the name of its feature and the game goes on.** A question then refuses and a
   number counts as 0. Events raised from events stop at a depth of 8. **One that throws 10 times in a minute is left out
   of that event until the restart**, and a critical line says so: on `TradeStart` it would refuse every trade of the server.
   Its other events, commands and packets go on. A question left out no longer refuses, so a feature is never the only thing
   that stops something harmful: that is refused by the core.
   - It is left out **per event, not per feature**. A feature that keeps state between two events (`PlayerEntered` and
     `PlayerLeft`) has to cope with one that never comes. A restart is the cure.
   - A listener or a packet handler **never throws on what a client sends**, or a player could turn it off for everybody. The
     security review of the feature (point 10) checks that.
   - **The operator should have an alert on that critical line**: until the restart, part of a feature is off.
5. **A slow listener is told, never removed**, unlike one that throws: it still gives the right answer. Each call is timed
   against the budget of its event. Ten calls over it, or one above 10 ms, write a warning with the feature, at most one a
   second. Turning it off would leave half a feature running because of a pause of the garbage collector. A listener that never
   returns stops the world, and nothing can stop it: after 5 s another thread writes which feature it is, and the server has to
   be restarted without it.

   | Event | Budget of one listener |
   |---|---|
   | `PlayerEntered`, `PlayerLeft`, `LevelUp` | 50 us |
   | `MonsterKilled` | 20 us |
   | `TradeStart` | 10 us |
   | `ExperienceGain`, `ItemDropChance` | 1 us |

   The metrics are `FeatureListener` (time) and `FeatureFailures`, both by feature and event.
6. **A mistake stops the start and says whose it is:** a repeated id, command or quest, a packet the core handles, a bad
   setting, a section of `Features` that belongs to nobody. Half a feature is worse than none. The last line says it and the
   exit code is 78, as for wrong data.
7. **A feature does not replace the core.** It takes only the packets nobody handles, or whose handler is marked
   `[PlaceholderHandler]` ("not available yet"), and gets them only while it is on. **It then validates everything in the packet
   itself** (position, distance, amounts, owner, how often): the core only checks the length and the phase of the connection.
8. **What moves items or yang between owners, decides who may be online or decides a hit stays in the core.**
9. **An update is a restart.** Code is never unloaded nor loaded again in a running server: unloading in .NET waits for the
   last reference, and one forgotten reference keeps everything in memory.
10. **A feature is trusted code.** Nothing separates it from the server: it reaches the database, the keys and every player. So
    each one gets a security review of its own, by the `security-engineer`, before a real server turns it on, and again when it
    changes what it reads from a client or what it gives to a player.
11. **The most the features can add to the drops is 500 %, all of them together: six times the chance** of each item. It
    multiplies with the bonuses of the player, the premium and the server rate (`Game:Rates:Item`): with a rate of 200, twelve
    times. It moves the chance, not the amount, and not the gold of a kill; yang written as an item in a drop table does
    count, by its chance. The experience has the same limit, and a kill never gives more than a tenth of the level. A server
    that wants less writes less in the feature: the core does not know what is too much for its economy.
12. **Outside DLLs may come later** (option 3), when somebody asks, on the same `IFeature`, with a list of hashes kept by the
    operator. **No scripting language** (option 4): quests are C# already and dungeons will be data.
    *Changed for quests by [ADR-011](ADR-011-quest-language.md): they have a small language of their own. Features are still C#.*

## What the first feature showed

The daily event (`src/Features/DailyEvent`) references only `CorePluginAPI`, and nothing in the core knows about it. To get
there the contract needed three things that a list of events does not give:

- **a clock on the tick** (`IGameTimers`), because `EventSystem` is not in the contract;
- **the interfaces of the commands**, which lived in `Game.Commands` and moved to `CorePluginAPI`;
- **a way to say who owns a command**, so two features with the same name are an error (`ICommandManager.Register(Type)`).

## Still missing

The contract covers what the first feature needed. The next ones will ask for these, and each is built with the feature
that needs it:

| Missing | Today | Who needs it first |
|---|---|---|
| **Quests** | A feature can bring one, but the class `Quest` is in `Game.Server`, so the feature references the server and not only the contract | A daily quest, a conversation with an NPC |
| **Tables of its own** | There is one `GameDbContext` with the migrations of three databases. Numbers of a character and their rankings are in `IScores`; other rows do not fit anywhere | The friends list, when it becomes a feature |
| **Using up an item** | `UseOneAsync` spends an item and saves its effect together, or neither. It is internal to `PlayerEntity`, and an item with an effect of its own is a branch in `ItemUseHandler` | A new item effect |

## Consequences

- A feature is a folder, a line in the executable and a section in the configuration.
- Whoever wants to add C# has to build the server, until option 3 exists.
- Two handlers of one packet are an error, where before the alphabet chose the winner.
- The six old interfaces are gone. Nothing called them, so nothing can miss them ([API-BREAKS.md](../project/API-BREAKS.md)).
- `Pallasite.API.Features` is small so that it can stay stable. The rest of `CorePluginAPI` still changes.
- There is one more thing to look after: the time the features take in the tick. The budget is per listener, so many
  features that are all within it can still be too much together.

## Alternatives refused

- **Priorities between listeners:** they turn a conflict into a number. Facts, refusals and sums have no conflict.
- **Listeners that return a `Task`:** the old interfaces did. Waiting for it blocks the tick, and not waiting takes the
  listener off it.
- **Timing one call in 64:** cheaper, but the warning then names the slow feature late or never. These events are rare
  enough to time every call.
- **An own switch per listener at run time**, to turn one off or back on: `Enabled` and a restart do it. Worth it when a restart
  costs too much.
