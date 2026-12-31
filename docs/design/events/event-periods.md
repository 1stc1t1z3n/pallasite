# Event periods

State: **built** (the period, its drops, the daily event, and quests that know a period:
[quest-language.md](../quests/quest-language.md), 3.10). None is configured by default, so nothing changes for anybody. The options are in [Game settings](../../guide/configuration/game.md#periods).

## 1. What it is for

The seasonal events of the classic game were plain: for some days the monsters could also drop something. A **period** is a name with a start and an
end (date and time); a **period drop** is an item every kill may give while its period is on.

## 2. What is classic and what is our choice

Public page: [Gameforge, Metin2 events guide](https://gameforge.com/en-GB/games/metin2-events-guide.html). It describes events that last for a while
and in which defeating monsters gives event items, and the chest event in which monsters of the player's level range drop chests for some hours.

| Rule | Source |
|---|---|
| For a while, monsters also drop an event item | the page above |
| Which items at which feast (pumpkins, roses and chocolates, hexagonal chests, moonlight chests), their dates and chances in 2008 to 2010 | no public source; the operator writes them |
| The chance, the level range of the monsters, any rank and metin stones too | our choice |
| Dates and time written in the configuration, in one time zone | our choice |
| A notice at the start and at the end | our choice |

## 3. Rules

- A period is on from `Start` and no longer at `End`. The clock of the server is asked once a second, as for the daily event: no restart, and a
  server that starts inside a period has it at once. Periods may overlap. With several cores, give them the same configuration and keep their clocks
  synchronised. The server writes a warning when its clock moves by a minute or more against the time that passed: a period may have begun or ended by it.
- Times are wall clock times of `Game:Periods:TimeZone`. On the night the clocks go forward, a time that does not exist counts as one hour later; on
  the night they go back, a time that happens twice is the second one.
- A period drop is **a common drop**: it is rolled with them, and everything that changes their chance changes this one (the level difference, the
  server's item rate `Game:Rates:Item`, the player's bonuses, the daily event). So the server's drop rate **counts**, and `Chance` 100 is certain only
  where none of those lowers it. Who owns it, and which monsters give nothing, are also those of the common drops.
- Two things differ from `common_drop_item.txt`: the level range is **of the monster** (there it is of the player), and there is no section per rank.
- The level difference of a boss (ranks boss and king; a metin stone is not one) is read from the **bosses' table**, that of the others from the other
  table. So mind a `Chance` near 100 on a wide level range: whoever hunts at or below a monster's level gets the item from nearly every kill, and
  who is far above it, from few; and the two tables give different numbers for the same difference.
- Which kills roll it: every rank and metin stones, a called monster that pays, and a monster with no experience in a copy of a map (on the field
  `Game:Drops:NothingWithoutExperience` stops it, as it stops the other drops). Not the kills of a map whose rules give no drops, and not a called
  monster that gives nothing.
- The window that lists what a monster drops does not list period drops.
- Every player online reads a notice, in their language, when a period begins and when it ends. Who logs in during one is not told.

**People of a period.** `Game:Periods:People` puts an NPC on a map for a period (a feast's seller): he is placed when it begins, or when a server starts inside
it, and taken away at its end or `DaysAfter` days later, on every channel that runs the map. An NPC that a spawn file of the map already has at that spot is
left alone. Our choice; no public source. A quest may name him as any NPC.

## 4. Why in the options and not in the drop files

`common_drop_item.txt` has one line per level with four columns, one for each rank, in the format of the classic data: there is no place for a
period, and the file may be written again by `drop_tables.py`. In the options a drop stands beside the period it names, and a wrong name, date or
item stops the start with a line that says which.

## 5. The daily event

An entry of `Features:daily-event:Schedule` may name a period (`Period`): it counts only inside it, and an hour that the end of the period cuts
ends there. `/event start` is not tied to a period.
