# Market, boxes and arenas: would they be better as features?

> **History.** The study behind [ADR-008](../decisions/ADR-008-features-as-modules.md); the market and the arena were built afterwards.

Study of the `tech-lead`, 22 December 2026, on `main` (`bedac7126`) and the open branches of the market. It is about the contract
of [ADR-008](../decisions/ADR-008-features-as-modules.md) and changes no decision of it. Nothing here is built.

| | As a feature? | Why |
|---|---|---|
| **Boxes** | **No** | They are content already: a new box is a group in a file, and without the file there are none |
| **Market** | **No** | It moves items and yang between owners (ADR-008, point 8), and it is safe because each purchase is one write unit |
| **Arenas** | **Half** | Who may hit whom is of the core. Queues, tournaments and rankings are what each server wants its own way |

So nothing that exists moves, and the arenas would be the first real user of the contract after the daily event.

## What each would gain and lose

**Boxes** (370 lines and a branch in `ItemUseHandler`)
- Gain: `ItemUseHandler` without that branch.
- Lose: the box that goes and the prizes that come are one write unit, made with internals (`BeginCommitUnit`, `QueueItem`, the
  marks of the bag) that a feature does not reach.

**Market** (about 1,300 lines in `Game.Server`, 5 packets, 4 tables, new kinds of write in `WriteBehindQueue`)
- Gain: these lines out of the core. Turning it off is no gain: `Game:Market:Enabled` does it.
- Lose: the listing, the item, the yang of both and the sale are written together or not at all, and a table outside
  `GameDbContext` cannot be in that unit. A private shop writes its sale there too, so the core would depend on a feature.
  Erasing an account empties its listings, in the **login process**, where no feature is loaded.

**Arenas** (no design yet; this assumes teams in a copy of a map, [instances.md](../design/dungeons/instances.md))

| Core: the match | Feature: the organisation |
|---|---|
| Two teams, a place for each player in a copy, the exit whatever happens | The queue, the pairs, the levels, the calendar |
| Who hits whom: `PvpManager` asks the guild wars today, and would ask the match too | Rounds, tournaments, commands, announcements |
| What a death costs, the clock, who won | The ranking, and which prize for whom |

- Gain: other rules are another folder, a mistake in the calendar cannot break the combat, and a feature that fails leaves the
  match to end by itself.
- Lose: one more border to keep (`TryStart(teams, rules)` and the event `MatchEnded`). For 1v1 alone it is not worth it; with
  5v5 and weekly tournaments, as in the roadmap, it is.

## What the contract lacks, smallest first

Each is built with the first one that needs it, as ADR-008 says. Nobody needs 1, 3, 7 or 8 today.

| | Missing | What it would be | First user | Size |
|---|---|---|---|---|
| 1 | A name in the item log | `MoveReason` is a closed list: one value `Feature`, with the id of the feature in the line | step 3 | S |
| 2 | "May this player do this now, and if not, why" | One question in the core. The trade and the market ask it, and the dungeon and the queue of an arena will, each with a list of its own | arenas | S |
| 3 | **Using up an item** | `UseOneAsync` spends one and saves its effect together: it goes to the contract as it is, with a table *item number, who uses it* that `ItemUseHandler` asks first. A number with two owners stops the start | the next item effect | S |
| 4 | Spend and give, all or nothing | These go, those come, one unit. `OpenBoxAsync` and `Quest.CompleteAsync` each have a copy: they become one in the core first, under the tests they have | prizes of the arenas | M |
| 5 | Numbers of a player | What `QuestState` gives (whole numbers saved with the player, 256 for each), without being a quest: points, wins, "already today" | ranking | M |
| 6 | The best 100 by one of them | With the players who are offline: an index, and a query outside the tick | ranking | S, after 5 |
| 7 | Packets of its own | The structures are in `Pallasite.Protocol` and the client has to know them. Until then: commands and texts | a window | M, and the client |
| 8 | **Tables of its own** | A `DbContext` and migrations for three databases, for each feature | nobody | L |

**Tables are last on purpose.** They are outside the write unit of the player, so nothing worth items or yang can be in them, and
the job that erases accounts does not know them, so personal data would stay behind. Steps 5 and 6 have neither problem: they are
in tables of the core, erased with the player, and they are enough for a ranking.

## Proposal

1. Boxes and market stay. The branches of the market go on as they are.
2. Step 4 can go in the backlog now: it takes a copy out of the core, whatever happens with the arenas.
3. The `game-designer` writes the arenas in the two halves above. Order: copies of maps (DG-02, DG-03), the match, then the
   feature with steps 2, 5 and 6.

**For the owner:** only 1v1 at first, or also 5v5 and tournaments? With 1v1 alone everything stays in the core and the split waits.
