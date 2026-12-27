# Refined ore in jewellery, and the Mining Guide

Status: design, nothing built. It completes what `mining.md` lists as not built. Owner to build it: `gameplay-engineer`.

Public pages: [Mining](https://en-wiki.metin2.gameforge.com/index.php/Mining), [Bergbau](https://de-wiki.metin2.gameforge.com/index.php/Bergbau),
[Diamond](https://en-wiki.metin2.gameforge.com/index.php/Diamond), [Jade](https://en-wiki.metin2.gameforge.com/index.php/Jade).
**(ours)** marks a choice no public page gives.

## What the pages say

- Refined ore raises the **fixed** bonuses of bracelets, earrings, necklaces and belts. The added bonuses are untouched.
- A piece takes only its own material (copper ore in copper jewellery, silver in silver, and so on).
- A piece has no slot until a **Diamond** opens one. It can fail. At most 3 slots.
- Only the ore put in last runs its clock, and only while the piece is worn. When it ends that ore is gone, the slot stays open and empty, and the clock of the one before runs.
- Putting ore in again before the clock ends sets it back to full.

| Slot | Lasts | Adds to the fixed bonuses |
|---|---|---|
| 1 | 24 h | 10 % |
| 2 | 12 h | 10 % |
| 3 | 6 h | 20 % |

The German page says "under 10 %" for slot 1; we take the English page's 10 %.

## Rules to build

1. **Diamond on a piece** (`ItemUseToItem`, CG 60): opens the next slot with `Game:Jewellery:SlotChance` percent, default 30 **(ours)**; a failure uses up the diamond and changes nothing else **(ours)**. Refused, the diamond kept: not jewellery or a belt, 3 slots open already.
2. **Refined ore on a piece**: with an open empty slot it fills the next one; with every open slot full it sets the running clock back to full **(our reading of the last line above)**. It never fails **(ours)**. Refused, the ore kept: no open slot, the wrong material, the running clock already full.
3. Both only on a piece in the bag, not worn, not in a trade, the sash window or a write in flight (the same question as refining).
4. **The bonus**: each fixed apply of the item proto, and the defence a belt may have, times the sum of the filled slots' percents, rounded down, at least 1 when a slot is filled **(ours)**. Added and removed with the piece, as the metin stones are.
5. **The clock** runs only while worn and the player is in the game. No per tick visit: one event at the end of the running slot, set at wear and login, cancelled at unwear and logout, the time left written then.
6. **Refining the piece** keeps the slots and the ores (as refining keeps sockets); the bonus is worked out from the new item.
7. One write unit for the diamond or ore and the piece. The server decides everything; the client only asks.

## Data

- `jewellery_ores.txt`, the operator's file, one line per material: `oreVnum jewelleryVnum[-jewelleryVnum]...`. No file (the default): the system is off and says so once in the log. The repository ships no item numbers.
- `Game:Jewellery`: `DiamondVnum`, `SlotChance`, `Hours` (24, 12, 6), `Percents` (10, 10, 20).

## Open questions, before the code

1. **What the client reads.** An item has three sockets. Which of them the client shows as open slots, filled slots and time left must be found by watching the client draw a tooltip with test values (`protocol-engineer`). Nothing here assumes it.
2. **The clocks below the running one.** A lower ore keeps the time it had left when the next one went in. Kept in the sockets this may not fit beside what the client shows. Recommended: keep the three times left on the item on the server (a column, `persistence-engineer`) and send the client only what it draws. The cheap way (a lower ore starts over at full) gives time away for free and is not recommended.
3. **Belts**: whether the belts of the operator's data have fixed applies at all.

## Mining Guide

The page says the book teaches the Mining skill, one book for every level, up to the last grade (40, P), and that a higher level gives more ore per dig. `mining.md` has the skill raise the chance, 1 % per 4 levels; the amount stays as built.

- `Game:Mining:GuideVnum`, 0 (off) by default.
- A use reads one level, with the chance, the wait, the experience cost and the scrolls of a skill book **(ours)**; refused at 40, transformed, or without a skill path, the book kept **(ours)**.
- The Mining skill takes no points (the guide is the only way).

## Pieces, in order

1. The Mining Guide (small, no client unknowns).
2. The client probe of question 1.
3. Slots and ore with the bonus, then the clock. Each with unit tables, a write refusal test and an E2E: open a slot, fill it, wear it, see the bonus, let it end.
