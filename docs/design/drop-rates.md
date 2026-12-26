# Server rates of items and yang (BAL-01)

`Game:Rates:Item`, `GoldDrop` and `GoldAmount`, in percent, each 100 (x1) unless configured, 0 to 100000, checked at start,
shown in the management API's `GET /status` under `rates` next to `exp` (ADR-007). They are plain numbers, not per level range:
the backlog asks for level ranges only for experience. The launch values are the owner's; the code and the launch profile
change nothing.

## Where each rate is applied (one function each)

| Rate | Function | What it multiplies |
|---|---|---|
| `Item` | `DropProvider.CalculateDropPercentages` | The drop percentage of the kill (`delta`) that every item table reads: common, by monster group, level and etc drops, and the spirit stones of a metin. It is the last step of that chance, after the level difference, the mall bonus (the rank bonus is added to it: with `Game:Drops:RankBonus` on, the rank of the player who owns the kill adds 1, 2, 3 or 5 % for the four positive ranks, so 20 % of mall and 5 % of rank make +25 %, not two steps one on the other), the premium and the gloves; the range of the dice is untouched |
| `GoldDrop` | `DropProvider.GoldDropPercent` | The chance that a kill drops yang, after the rank, the bonuses, the cap of 100 and the level difference. It is not capped again: the roll is 1 to 100 |
| `GoldAmount` | `DropProvider.CalculateGoldDrops` (the pile) | The amount of each pile, after the lucky multipliers and the split into piles |

All three go through `RatesOptions.Scale` (long, never negative, never wraps).

## Yang that comes from an item table

An entry of item number 1 in a drop table (`common_drop_item`, a `Drop` group, the etc drops) is yang, not an item. For whoever
runs a server, "yang x2" means all the yang a monster drops, so it follows `GoldAmount` in its **amount**
(`DropProvider.TableYangAmount`, applied when the ground item is made in `MonsterEntity`), like the piles of a kill. Its
**chance** does not follow `Item`, or "items x2, yang x2" would give x4 chances: `CalculateDropPercentages` gives the kill's delta with
the item rate and, next to it, the same delta without it (`yangDelta`), and a table reads one or the other by the item
(`DropProvider.TableDelta`), so it is exact and an item rate of 0 stops the items and not this yang. It does not follow `GoldDrop`
either: that is the chance of the kill's own piles. A yang rate of 0 makes no ground item at all, and an amount is cut at what a
character can hold. The chance of a whole `kill` group is the group's, not the item's, so it follows `Item` like the other items of
the group. The wiki export shows both for item number 1, from the same functions.

## Places that create yang or items by chance, and the rate

| Place | Rate |
|---|---|
| Monster kills (item tables, metin spirit stones) | `Item` |
| Metin stone kills (they are monsters: the same tables and the stone's spirit stones) | `Item` |
| Yang of a kill (monsters, stones, bosses) | `GoldDrop` and `GoldAmount` |
| Chests and boxes | None exist in the core today; when one does it must go through the same function as a drop |
| Quest rewards | Not chance: fixed items and yang. Not touched, on purpose: a rate would change what a quest promises |
| Refine, sockets and skill books (random outcomes) | Not drops: they change an item or consume one. Not touched |
| Yang a player drops, the shop, trades | Not created by chance. Not touched |
| Experience | Its own rate, `Exp`, by level range |

## Order with the daily event's percentage

The features contract (ADR-008, not merged yet) lets a feature add a percentage to the chance of an item drop
(`ItemDropChance`: the listeners' percentages are added, then limited). The order to keep when it is wired is: the chance of the
kill with the player's bonuses, then the **server rate `Item`**, then the **percentage of the features** on that result, as
`delta + delta * percentage / 100`. So a rate of x2 and an event of +50 % make x3 over the base chance. The experience (the
`ExperienceGain` hook) follows the same order: the rate of `Exp`, then the event's percentage, the cap of a tenth of the level
last.

## The most yang a character holds

One rule in one place (`YangLimit`): a character ends below 2,000,000,000 yang. Every flow that adds yang asks it: a pickup, a sale to
an NPC, a trade, a private shop, a quest reward and the GM commands `/gold` and `/set ... gold`. A character that is at the limit or
above it keeps what it has and gains nothing more until it is below; giving yang away is never refused. A pickup that would pass it
is refused whole with a text, and the pile stays on the ground (the claim is not taken), for anyone: nothing is split and nothing lost.
What is given back (a failed write, a refused guild fee, a refused refine) puts back what was taken and never asks. A pile or a table's
amount is cut at 1,999,999,999, what one character can hold, so no pile exists that nobody could ever pick up.
