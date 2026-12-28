# Guild land and buildings (CG-14)

A guild buys a plot on a village map and puts buildings on it: its own smiths, an alchemist, the altar of power and decorations. Design only. **Defaults are the original's rules of about 2008 to 2012**; what is ours or newer is off, in the last section.

Marks in this page: `[n]` is a public page of section 5; **our choice**; **ask** is a question of section 6, for which no public source was found. Nothing marked "ask" is built until it is answered or decided.

## 1. The rules a player sees

### Getting and losing land

| Rule | Value | From |
|---|---|---|
| Who buys | the guild leader, at the land agent of the village | [1] [2] [4] |
| Guild level | 10 | [1] [2] [4] |
| Members needed | 8 by one page only; default none | [5]; **ask** Q1 |
| Price | 40 million (small plot) to 70 million yang (large plot), by plot | [1] [2] [4]; [4] says 45 million on the third map and 60 million on the first |
| Whose yang pays | the leader's own | **ask** Q2 |
| Lands of a guild | one | [6] |
| Upkeep | none | **our choice** until Q3 is answered |
| Lost | when no member has logged in for 90 days, and when the guild is disbanded; the land is for sale again | [2] |
| Given up by hand | | **ask** Q4 |

- **Which maps:** the first map of each kingdom, around the village, and the guild land map of the third village [1] [2] [5]. Here: `metin2_map_a1`, `b1`, `c1` and the maps with land among `a3`, `b3`, `c3`. The plots themselves (map, rectangle, size, price) are content (section 3). Which maps of the realm have plots, and how many, is **ask** Q5.
- Each plot has a flag; pointing at it shows the guild that owns it [1] [2].

### Who builds and pulls down

- The build mode is a button only the leader sees; it shows the real size of the plot [1] [2].
- He chooses an object, turns it, places it. Once placed it is neither moved nor turned [1] [2].
- Nobody, the leader included, may stand where the object goes [2].
- Pulling down: the leader (**our choice**; whether a rank may too, and what comes back, is **ask** Q6). Default: nothing comes back.

### The buildings

The house comes first; nothing else is built without it [1] [2] [3] [5]. Materials are foundation stone, trunk and plywood.

| Building | Yang | Stone | Trunk | Plywood | Gives | From |
|---|---|---|---|---|---|---|
| Guild house | 20,000,000 | 20 | 30 | 25 | lets the rest be built | [1] [2] [3] (20 plywood in [6]) |
| Weaponsmith, armour smith, jeweller (one of the three) | 20,000,000 | 20 | 30 | 20 | refining with 10% more chance than the village smith (read as 10 points, Q17) | [1] [2]; "one of the three" [6] |
| Alchemist (one ore) | 20,000,000 | 15 | 20 | 25 | smelts ore; another ore for 3,000,000 yang | [1] [2] [3] |
| Altar of power | 25,000,000 | 25 | 25 | 25 | more members; 3 levels | [1] [3] [5] [6] |
| Guild logo | 3,000,000 | 0 | 5 | 5 | shows the guild's symbol | [1] [2] [3] |
| Stones (10 kinds) | 300,000 | 5 to 9 | 0 | 0 | decoration | [1] [2] [3] |
| Trees (9 kinds) | 2,000,000 | 0 | 5 to 9 | 0 | decoration | [1] [2] [3] |
| Walls and gates | | | | | | **ask** Q7 |

- One house, one smith, one alchemist, one altar on a plot [6]. How many decorations: **ask** Q8.
- **Space:** each object takes a rectangle of ground, turned with it, inside the plot and not over another. No public page gives the sizes: they come with the object table of the realm (content, section 3), as the footprints of monsters do not live in this repository either.
- **Materials drop** from: stone from the Chief Orc, the Nine Tails, the yellow tiger ghost and the flame monsters [7]; trunk from the spider queen and ice creatures, plywood from frogs and the flame king [4]. They are rows of the realm's drop tables; the engine needs nothing for them.

### What the smiths and the altar do

- **Smiths.** A click or an item handed to the smith opens the refine window of the village smith, with the chance raised by 10 points [1] [2] (**ask** Q17). A weaponsmith takes weapons; the armour smith armour, shields and helmets; the jeweller shoes, earrings, necklaces and bracelets [2]. Members pay less and others pay the guild a share: the pages disagree (5 percent off in [4], 10 in [6]; a share of 5 percent to the leader in [4]). Default: the village price, no share, until Q9. Failure destroys as at the village smith (**our choice**; **ask** Q10).
- **Alchemist.** Smelts ore into the refined stone used in jewellery [2]. The smelting itself is not built here yet (`mining.md`); the building waits for it. Its chance, price and the owner's cut: **ask** Q11.
- **Altar of power.** Raises the most members the guild may have: 6 at the first level, 88 in all at the top, so 18 over the three levels [1]. Each level as 6, and the price of levels 2 and 3, are **ask** Q12. The limit comes on top of the limit by guild level.

### What others see and may do

- Everybody sees the flags and the buildings; anybody may use the smiths and the alchemist [6] [8], of any kingdom (**ask** Q13).
- A plot is not closed: without walls anybody walks over it, and buildings block the way like the walls of a village (**our choice**). Fighting on a plot follows the map.

## 2. What we have

| Thing | State |
|---|---|
| Guild, ranks, level, guild skills and spirit | done (`guilds.md`); guild level goes to 20 |
| Member limit | 32 at every level today; the altar adds to a limit that should also grow with the level (gap, **ask** Q14) |
| Guild money (deposit and withdraw, `0x50`/13 and 14) | not built |
| Guild symbol upload (`0x70`) | read and dropped; the logo object needs it |
| Refining | done, at village and dungeon smiths (`item-upgrading.md`); `RefineInformation` `0x77`, `RefineRequest` |
| Smelting ore | not built |
| Has-land flag | `GuildInfo.HasLand` (`0x4B` sub `0x08`), always false |
| Blocking ground | map attribute `OBJECT` (bit 7), already refused by movement and monster paths; read from the map files only, nothing changes it while the server runs |
| Entity type for a building | `EEntityType.BUILDING` (5), unused |
| Affects | `BUILDING_CONSTRUCTION_SMALL`, `_LARGE`, `BUILDING_UPGRADE` flags, unused |
| Land list, building placement and removal packets | **not there**, neither in the protocol library nor in the table of `client-packets.md`. The protocol-engineer reads their names and numbers from the client before PR 2; no public source gives them |
| Object table (which objects, footprint, cost) and plot table | not there |

## 3. How it is built here

- **Content.** `lands.json`: id, map, rectangle, price. `buildings.json`: id, the number the client draws, kind (house, smith, alchemist, altar, decoration), footprint, yang, materials, limit per plot, level. The realm's own numbers are its files; the repository ships the classic costs of section 1 and no coordinates or footprints of the original.
- **Tables** (three databases). `GuildLands` (land id as key, guild id unique, bought at, last member login). `GuildBuildings` (id, land id, object id, x, y, turn, level, choice). A purchase is one write unit: the land row, inserted only if the key is free, and the leader's yang; both or neither, as the founding fee.
- **Who owns the state.** The process that runs the map holds its plots and buildings in memory; the database row decides who owns a plot. With several processes each loads only its maps; the guild's "has land" is read from the row.
- **The tick.** Requests are checked and applied on the tick: rank, level, yang, materials, place. Rows go to the write queue. Nothing is shown as done before it is in memory, and a refused write ends the sessions as elsewhere, so the next load reads the database. The 90 days are looked at when the server starts and once a day, never per tick.
- **Walls and movement.** A building marks the cells of its footprint as `OBJECT` in an overlay of the map; taking it down restores what the map file had, never clears it. The movement check and the monsters' paths read the same cells, so neither needs new code. The overlay is filled before the first player enters. Players and monsters found inside a footprint at load are put at the nearest free ground.
- **Seeing.** A building is an entity on the spatial grid like an NPC; who comes near gets it, who walks away loses it. Plots of a map are sent on entry. Both packets wait for the protocol-engineer (byte tests, rule 4).
- **Start checks.** Plots inside their map and not over each other, a spawn point, an NPC, a portal or a safe zone's entry; every object with a footprint, a known NPC number where it has one and materials that are items; prices not negative. A row that names a plot or an object the files no longer have is logged and not loaded, never deleted.
- **Abuses to stop**, each with a test:
  - the same plot bought twice at once, or a second plot for one guild;
  - a request from who is no longer leader, or with a guild that was disbanded meanwhile;
  - an object outside the own plot, over another, over a character, or with a turn or number the client should not send;
  - buildings arranged to shut a character in (leaving is always possible by the ordinary return to the village);
  - placing and pulling down in quick turns to block a fight (a pace per guild);
  - materials or yang that are not there, or spent twice by two requests in one tick;
  - a refine confirmed at a smith that was pulled down meanwhile, or from far away;
  - a land lost while its owner is building.

## 4. PRs in order

| PR | What | E2E |
|---|---|---|
| 1 | Plot file, `GuildLands`, the land agent, buying, `HasLand` | a guild takes a plot; a second guild is refused; still owned after a restart |
| 2 | Object file, `GuildBuildings`, the guild house: the packets, placing, the overlay, seeing it | a leader builds; a member is refused; another bot sees it and cannot walk through; still there after a restart |
| 3 | Pulling down; loss by disbanding and by 90 days | after disbanding the ground is walkable and the plot sells again; the same with a moved clock |
| 4 | The three smiths | a stranger refines at the guild's smith with the higher chance; refused after it is pulled down |
| 5 | Member limit by level (if Q14 says so) and the altar | a full guild takes one more with the altar, and cannot without it |
| 6 | Stones and trees; the logo after the symbol upload | a tree blocks and is seen |
| 7 | Alchemist, after smelting exists | ore is smelted at the guild's alchemist |
| 8 | Discounts and the guild's share, after Q9 and guild money | a stranger's fee reaches the guild once |

PR 2 is the large one; if it does not fit, the packets with their byte tests go first.

## 5. Sources

Public pages, read on 2026-12-28. Old revisions are used where there are any.

1. German wiki, guild land, revision of 31 Dec 2012: `https://de-wiki.metin2.gameforge.com/index.php?title=Gildengrundst%C3%BCck&oldid=201730`
2. The same page, revision of 8 May 2010: `...&oldid=141741`
3. Polish wiki, guild, revision of 23 Apr 2012: `https://pl-wiki.metin2.gameforge.com/index.php?title=Gildia&oldid=36287`
4. French official board, guide to guild buildings (2012, edited 2014): `https://board.fr.metin2.gameforge.com/index.php?thread/168620-guide-des-b%C3%A2timents-de-guilde/`
5. A player's page in Polish, undated: `http://mett2.blogspot.com/p/gildia.html`
6. French wiki, guild land (undated, and of a later version with auctions; used only where marked): `https://fr-wiki.metin2.gameforge.com/index.php/Terrain_de_guilde`
7. German wiki, foundation stone: `https://de-wiki.metin2.gameforge.com/index.php/Fundamentstein`
8. English wiki, guilds, revision of 21 Oct 2013: `https://en-wiki.metin2.gameforge.com/index.php?title=Guilds&oldid=27862`

Today's English and German pages describe a later game (auctions, a daily tax, building levels, a warehouse): `https://en-wiki.metin2.gameforge.com/index.php/Guilds`.

## 6. Open questions (behaviour only)

1. Does a guild need a number of members to buy land?
2. Is the land paid with the leader's yang or with the guild's money?
3. Is there a recurring fee to keep land?
4. Can the leader give land up or sell it, and does anything come back? What happens to the buildings?
5. Which maps have plots, how many on each, and at what price each?
6. Who may pull a building down, does it cost or return anything, and may a rank other than the leader build?
7. Are there walls and gates? What do they cost, how are they placed, who passes the gate?
8. How many stones and trees fit on a plot: any number, or a limit?
9. What do members and strangers pay at the guild smith, and what part reaches the guild, when and to whom?
10. When refining fails at the guild smith, is the item destroyed as at the village smith?
11. At the guild alchemist: the chance, the price, and what the owner gets.
12. Altar of power: how many members at each of the three levels, and what do levels 2 and 3 cost?
13. May players of another kingdom use the buildings, and at what price?
14. How does the most members grow with the guild level?
15. When the guild house is pulled down, what happens to the other buildings?
16. Is there a waiting time between losing or giving up land and buying again?
17. The guild smith's "10% more chance": are 10 points added, or is the chance a tenth higher?

## Ours or newer, off, for later

Land by auction; a daily fee; building levels paid with experience; a guild warehouse on the plot; a blessing shrine; moving a placed building; price set by the owner; a share of every sale on the plot.
