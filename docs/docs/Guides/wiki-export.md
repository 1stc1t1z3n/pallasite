# Export for a wiki

`pallasite-wiki-export` writes the data of a server as players may read it, for a wiki to import. It reads the same files as the game server,
through the server's own loaders, so what it says is what the realm does. It needs no database, cache or network, and the server may be running.

```shell
dotnet run --project src/Tools/Pallasite.WikiExport -- <server-folder> <output-folder>
```

- `<server-folder>` has the `appsettings.json` of the game server and its `data` folder. An `appsettings.Production.json` and the environment
  variables count too, as in the server.
- `<output-folder>` is created. Its files are replaced, `export.json` last: without that one the export is not whole.
- What the loaders complain about goes to the error output. A line the game skips is missing in the wiki too.

## Maps

The export has the maps of the `maps` setting. The server knows a map by its folder and a wiki by a number, so `data/maps/index` gives the
number of each, one `number folder` per line. A map without a number is left out, and the error output says so. Folder names never go out.

## Files

Each file but `export.json` is a list with one row per line, in the order of the numbers. The same data gives the same bytes, so comparing two
exports shows what changed.

| File | Each row |
|---|---|
| `export.json` | One object: `format` (1), `serverVersion`, `atUtc` and the rows of each file |
| `items` | `id`, `name`, `type`, `subtype`, `size`, `restrictions`, `wearSlots`, `limits`, `bonuses`, `values`, `buyPrice` and `sellPrice` (of the table, for one; `unitsPerYang` turns them around), `upgradesTo`, `upgradeSet`, `obtainable` |
| `monsters` | `id`, `name`, `kind`, `rank`, `level`, `health`, `damage`, `defence`, `experience` (without the rate), `yang` (of the table, with `Game:Rates:GoldAmount`), `recovery`, `fights`, `races`, `behaviour`, `immunities`, `resistances` (negative is a weakness) |
| `skills` | `id`, `name`, `category`, the formulas as text, `flags`, `maxHits`, `range`, `requiredSkill`, `requiredLevel` |
| `maps` | `id`, `width`, `height` |
| `places` | `map`, `monster`, `count` (at the same time, on average), `respawnMin`, `respawnMax` (seconds), `areas` (up to three of nine parts of the map, the fullest first) |
| `drops` | `monster` or, for any monster of it, `rank`; `item`, `count`, `chance` (**% for each kill**, with the player at the level of the monster and without bonuses; `Game:Rates:Item` is in it), `rule`, `minLevel`, `maxLevel` |
| `shops` | `npc`, `items` with the price of the whole stack |
| `upgrades`, `scrolls` | The sets of the blacksmith, with chance and materials; what each scroll does |
| `bonuses` | `type`, `rare`, `weight`, `values` (5 levels), `maxLevels` by piece |
| `rules` | One row: experience table, experience rates, `yangChanceRate` (% over the chance of a kill giving yang), bonus of a party, the tables by level difference, sash cap, chances of adding and changing bonuses, blacksmiths |

`rule` of a drop: `each` is drawn on its own; `oneOf` is one item of a list, so only one of them comes out; `fromLevel` is only for players from
`minLevel` and does not change with the level difference; `common` is any monster of the rank, for players between two levels.

Names are the ones of the server's data, in one language. Types that are words are the names of the server's enumerations. New fields may appear
without changing `format`; a field that changes its meaning does change it.

## What stays in

- **Spawn points.** Only the part of the map goes out. With the exact points a bot needs no eyes.
- **Monsters that no exported map has,** with their drops, and shops whose keeper is nowhere: content still to come, or leftovers.
- **Doors, portals and the marks of areas,** which are in the table of monsters.
- Folder names of maps and models, the internal names of items and monsters, monster skills and the settings against cheating.
- Everything that is not game data: connection strings, credentials and players.

`obtainable` is false for an item that no exported monster drops, no shop sells and no upgrade gives. A quest or a command may still give it:
it means "not that the data says".
