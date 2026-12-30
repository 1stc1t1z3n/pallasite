# Export for a wiki

`pallasite-wiki-export` writes the data of a server as players may read it, for a wiki to import. It reads the same files as the game server,
through the server's own loaders, so what it says is what the realm does. It needs no database, cache or network, and the server may be running.

```shell
dotnet run --project src/Tools/Pallasite.WikiExport -- <server-folder> <output-folder> [--include-unobtainable] [--include-spots]
```

- `<server-folder>` has the `appsettings.json` of the game server and its `data` folder. An `appsettings.Production.json`, an `appsettings.local.json` and the environment
  variables count too, as in the server.
- `<output-folder>` is created. It cannot be the server's folder, inside it, or have it inside: publishing it would take the settings along.
- `export.json` is deleted first and written last: without it the export is not whole, and an importer must refuse it. The files of an older run
  are replaced, by their names; nothing else in the folder is touched. **Publish only `export.json` and the files it lists,** not the whole folder: anything else
  in it is not from the tool.
- What the loaders complain about goes to the error output. A line the game skips is missing in the wiki too. **Do not publish those messages:** they have
  the paths of the machine and the names of map folders.
- The exit code is 0 when it is done, 1 when the data cannot be read, 2 for wrong arguments and 78 when the game server would not start with this data.

## Maps

The export has the maps of the `maps` setting that are not in `Game:Maps:Closed`. The server knows a map by its folder and a wiki by a number, so `data/maps/index` gives the
number of each, one `number folder` per line. The spawn files of each map have [their own page](../Configuration/spawns.md). A map without a number is left out, and the error output says so. Folder names never go out.

## Files

Each file but `export.json` is a list with one row per line, in the order of the numbers. The same data gives the same bytes, so comparing two
exports shows what changed.

| File | Each row |
|---|---|
| `export.json` | One object: `format` (1), `serverVersion`, `atUtc`, `includesUnobtainable`, `zeroChanceDrops` (rows of `drops` with a `chance` of 0) and, in `files`, the number of rows of each file, for the importer to compare |
| `items` | `id`, `name`, `type`, `subtype`, `size`, `restrictions`, `wearSlots`, `limits`, `bonuses`, `values`, `buyPrice` and `sellPrice` (of the table, for one; `unitsPerYang` turns them around), `upgradesTo`, `upgradeSet`, `obtainable` |
| `brewing` | `npc`, `item` and `count` (what one brew gives), `chance` (%), `yang`, `level` (0: none), `quest` (the id of the quest that must be done, if any), `ingredients` (`item`, `count`), and for a dew `dew`: `bonus`, `strengths`, `seconds` and `shares` (in 100, of each step of the strength and of the time) |
| `wardsAndBoosts` | Only with `Game:Skills:WardAndBoost` on. The seventh and eighth skills: `id`, `name`, `kind` (`ward` takes damage off, `boost` adds it), `skill` (the class skill it is about), `class` (of a boost; a ward has none, anybody may choose it), `maxLevel`, `shares` (% of the damage at each level, from 1), `manual`, `book` and `soulStonePlus` (the items that teach and train it) |
| `monsters` | `id`, `name`, `kind`, `rank`, `level`, `health`, `damage`, `defence`, `experience` (without the rate), `yang` (of the table, with `Game:Rates:GoldAmount`), `recovery`, `fights`, `attackSeconds` (between two hits, from its attack motion and speed), `movement` (100 is the pace of its walking motion), `reach` and, if it is aggressive, `sight` (game units; these four only for what walks and hits), `races`, `behaviour`, `immunities`, `resistances` (negative is a weakness), `risesInto` (on an open map, the monster it gets up as: it has no drops of its own), and for who is in a dungeon `dungeons`: `dungeon` and `floor` |
| `skills` | `id`, `name`, `category`, the formulas as text, `flags`, `maxHits`, `range`, `requiredSkill`, `requiredLevel`, `obtainable` |
| `maps` | `id`, `width`, `height` |
| `places` | `map`, `monster`, `count` (at the same time, on average), `respawnMin`, `respawnMax` (seconds), `areas` (up to three of nine parts of the map, the fullest first; empty for a monster with a single place on the map) |
| `spots` | Only with `--include-spots`. Whole cells of a grid of 50 by 50 over a map: `map`, `left`, `top`, `width`, `height` (game units, from the north-west corner of the map; a square of `maps` is 25600), `respawnMin`, `respawnMax` (seconds) and `monsters`, each with its `count` on average |
| `drops` | `monster` or, for any monster of it, `rank`; `item`, `count`, `chance` (**% for each kill**, with the player at the level of the monster and without bonuses; `Game:Rates:Item` is in it), `rule`, `minLevel`, `maxLevel` |
| `questDrops` | The `drop` lines of the quests: `quest` (its id), `name` (`pt`, `en`), `rule` (`quest`), `item`, `percent` (as written, for each kill by a player who is in the step; no rate or bonus changes it), `max` (none drops once he holds this many), `monsters`, `seasonal` (`true` when it falls only in a period of `Game:Periods`; the data has no public date of a period, so its name does not go out), `tradeable` |
| `dungeons` | `id`, `name` (`pt`, `en`), `minLevel`, `maxLevel`, `minPlayers`, `maxPlayers`, `timeLimitSeconds` (of the whole run), `deaths`, `npc` (who lets the players in), `waitMinutes`, `sharedStone`, `floors` and `steps` |
| `shops` | `npc`, `items` with the price of the whole stack |
| `upgrades`, `scrolls` | The sets of the blacksmith, with chance and materials; what each scroll does |
| `bonuses` | `type`, `rare`, `weight`, `values` (5 levels), `maxLevels` by piece |
| `rules` | One row: experience table, experience rates, `yangChanceRate` (% over the chance of a kill giving yang), bonus of a party, the tables by level difference, sash cap, chances of adding and changing bonuses, blacksmiths and, only with `Game:Battle:MonsterRegen` on, `monsterRecovery` (`idleSeconds` without a hit before a monster recovers, and whether the metin `stones` do). Without it, the `recovery` of `monsters` is only what the table says, and no monster recovers |

`rule` of a drop: `each` is drawn on its own; `oneOf` is one item of a list, so only one of them comes out; `fromLevel` is only for players from
`minLevel` and does not change with the level difference; `common` is any monster of the rank, for players between two levels.

Names are the ones of the server's data, in one language. Types that are words are the names of the server's enumerations. New fields may appear
without changing `format`; a field that changes its meaning does change it.

## Dungeons

The dungeons of `data/dungeons` that are on. Each of the `steps` has a `floor` (steps that begin at the same place are one floor), a `goal`, `limitSeconds`,
`restSeconds` and `monsters`: `monster`, `count` (at once, on average; of each wave for a wave; none for one that only gets up, or for an NPC) and `from`:
`start`, `wave`, `threshold` (help a boss calls), `rise` (gets up when another falls), `object` or `npc`. The `kind` of a goal is `killAll`, `kill` (all of
`monsters`), `kills` (any, between the two numbers of `kills`), `findTheTrueOne`, `use` (the `item`, on the first of `monsters` if there is one) or `goOn` (rest, then
ask to go on). What the players have to find out stays in: all the candidates of `findTheTrueOne` are one `monster` with their `count`, a `use` with false
keys says no `item`, and with different objects no target. Floor 0 in `monsters` is the stone or NPC on the floor that everybody shares before the run. No positions go out.

A monster that is only in a dungeon has no row in `places`; its `dungeons` say where it is. It has rows in `drops` only if it can leave something there:
not one in `noDrops`, of a wave without drops, the help of a boss, or one that gets up as another.

A drop of chance 0 is below one unit of the server's draw on a plain kill. A drop bonus or a lucky kill raises the chance above it, so these rows stay.

## Quest drops

The quests are those a server with these files runs: `data/quests` and `data/quests/shipped`, without the ones in `Game:Quests:Off` and the shipped ones written
for monsters, items or NPCs this realm does not have. Only the `drop` lines go out, for exported monsters and those that count as them
(`Game:Quests:SameMonster`). A site can say "with the quest X". Errors in quest files go to the error output.

## What stays in

- **Spawn points.** Only the part of the map goes out, and for a monster with a single place, a boss, only the map and the time. With the exact points a bot needs no
  eyes. `--include-spots` is for who prefers a wiki with the places drawn on the map: it adds the spawn areas,
  grown to whole cells of a fiftieth of the map and with the ones on the same cells added up, so the points cannot be read back. A monster with a single
  place is left out of the spots, and so is every area where it appears with others: the guards would give a boss away. Here a single place is the same cells
  every time; in `places` it is a single point. It is the choice of who runs the server, and what is published cannot be taken back.
- **Items and skills no player can get,** by the exported data: an item that no exported monster or quest drops, no shop sells, no quest or dungeon gives as a
  prize, and that cannot be made or got out of items that can be had (the blacksmith, brewing, chests, the bag of spirit stones, fishing, mining, the
  Alchemist, the rings of an engagement). An NPC who does it has to be on a map or in a dungeon, or come with a building of guild land (`lands.json` with a plot
  on an exported map, `buildings.json`) whose materials can be had; he is then in `monsters`, without a row in `places`. What the staff hands out (the prize of a quiz, a command) does not count. A skill that is
  not of a class, takes no points and has no book that can be had; a ward or a boost whose manual cannot be had. The tool says how many. What refers to them goes too: an item whose upgrade stays in says it has none.
- **Monsters that no exported map and no dungeon has,** with their drops, and shops whose keeper is nowhere: content still to come, or leftovers.
- **Doors, portals and the marks of areas,** which are in the table of monsters.
- Folder names of maps and models, the internal names of items and monsters, monster skills and the settings against cheating.
- Everything that is not game data: connection strings, credentials and players.

## A realm being prepared

While the drop tables are not written almost no item can be had, and the export is nearly empty. `--include-unobtainable` also writes those items and skills, with
`obtainable` false, and `includesUnobtainable` true in `export.json`. **Its result is not to be published:** it tells the players what is still to come. A quest's
prize or a command may give some of them; the export does not say so.
