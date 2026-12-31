# Writing a feature

A feature is a project in `src/Features` that the server lists and the configuration turns on. The core does not know about
it. The reasons are in [ADR-008](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/decisions/ADR-008-features-as-modules.md),
and `src/Features/DailyEvent` is a complete example.

> [!WARNING]
> A feature runs with all the powers of the server: the database, the players' addresses, the keys. There is no sandbox.

## Steps

1. Create `src/Features/<Name>/<Name>.csproj` with a reference to `CorePluginAPI`, and add it to `Pallasite.slnx`.
2. Write the entry point:

   ```csharp
   public sealed class RainFeature : IFeature
   {
       public static string Id => "rain"; // the section Features:rain

       public static void Configure(IFeatureBuilder feature)
       {
           feature.AddOptions<RainOptions>().Validate(o => o.Percent is > 0 and <= 100, "Features:rain:Percent goes from 1 to 100");
           feature.Add<Rain>();
           feature.AddCommand<RainCommand>();
       }
   }
   ```

3. Write the listener. It hears each event it has an interface for:

   ```csharp
   internal sealed class Rain(IOptions<RainOptions> options) : IOn<PlayerEntered>, IModify<ExperienceGain>
   {
       private static readonly Text Welcome = new("rain.welcome", "Hoje chove.", "It rains today.");

       public void On(in PlayerEntered e) => e.Player.SendText(Welcome);

       public int Percent(in ExperienceGain e) => options.Value.Percent; // 50 is half more
   }
   ```

   A text writes a whole number of 1000 or more with the separator of the player's language (600.000 or 600,000). A number that is an id and not an amount (a vnum, a guild, a listing, a code) is written `{0:D}` in the template, and has none.

4. List it in `Executables/Game/Program.cs` and `Executables/Single/SingleHost.cs`: `Services.AddFeature<RainFeature>()`.
5. Turn it on: `"Features": { "rain": { "Enabled": true, "Percent": 50 } }`.
6. Test it: unit tests for its rules and an E2E with bots (`Tests/E2E/Features/FeatureTests.cs`).

## Events

| Event | Interface | When |
|---|---|---|
| `PlayerEntered` | `IOn<T>` | The player is on the map, after a login or a warp to this server |
| `PlayerLeft` | `IOn<T>` | The player left this server and its save has ended, well or badly. Once for each time it entered. Only the id and the name are left |
| `MonsterKilled` | `IOn<T>` | A player gave the last hit to a monster or a metin stone, after the drops and the experience |
| `LevelUp` | `IOn<T>` | The player has a new level. It may come in the middle of a kill: do not hit or kill anything here |
| `TradeStart` | `IAsk<T>` | A trade is about to open. Answer `null` to allow it, or the text the player reads |
| `ExperienceGain` | `IModify<T>` | The experience of a kill, for each player who shares it. After the server rate, before the limit of a tenth of the level |
| `ItemDropChance` | `IModify<T>` | The chance of every item drop of a kill, not of the gold. The player is who the drops belong to |

## Rules

- **Everything runs on the tick.** Return at once: no waiting, no database, no files, no locks.
- **Never `.Result`, `.Wait()` or `GetAwaiter().GetResult()` on the tick.** Since the tick carries its own synchronization context,
  such a wait no longer only blocks: it hangs the whole server, because the task it waits for needs the tick to go on.
- **Do not keep a player.** Keep the id and look the player up (`IWorld.GetPlayerByPid`), or the entity stays in memory
  after the logout.
- **Do not count on the order** of the features. The answers are made so that it does not matter.
- **Items and yang** move only through the methods of the core, inside `MoveScope.Begin(...)`.
- An exception is logged with the name of the feature and the game goes on. A listener that throws 10 times in a minute is left
  out of that event until the restart. A listener over its budget gets a warning. One
  that never returns stops the server.
- **Points, wins and other numbers of a character** go in `IScores`, asked for in the constructor of a class added with `Add<T>()`.
  Each feature sees only its own. They are changed by adding, in the database, also for a character that has left, and `TopAsync`
  gives the best of a list. Nothing worth yang or items goes there. One call changes at most 64 numbers. The rows of a feature
  protect against its own mistakes (it cannot touch another feature's rows), not against a hostile plugin: all plugins run with the
  server's rights, so install only the ones you trust.
- For work by the clock, ask for `IGameTimers` in the constructor: `timers.Every(TimeSpan.FromSeconds(1), Check)`.
- A packet can be handled only if the core does not handle it, or handles it with a `[PlaceholderHandler]`.
  Validate everything in it: the client can send anything, at any moment, as often as it wants.
- All the features together add at most 500 % to the drops or to the experience.
- A feature gets its own security review before a real server turns it on.
- A feature with a quest also references `Game.Server`, where the class `Quest` is.
- An id, the id of a text and the name of a command are never reused for something else.
