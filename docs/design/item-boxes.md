# Boxes with prizes (S2-68)

A box is an item that, used, goes and gives prizes: items, yang and experience. The prizes are in the operator's data, not in the code.

## The file

`special_item_group.txt` (EUC-KR, like the other drop files), read at start. One group per box:

```
Group PrizeBox
{
	Vnum	27060
	Type	special
	1	27001	20	70
	2	1	50000	4
	3	exp	900	1
}
```

| Part | Meaning |
|---|---|
| `Vnum` | the box item (it must exist in `item_proto`) |
| `Type special` | one line is chosen; the chances are weights (1 to 1,000,000; decimals allowed) |
| `Type pct` | every line is rolled on its own; the chance is a percent (1 to 100; decimals allowed: `1.67` is one in sixty) |
| line `index item count chance` | the item is a number, `1` for yang or the word `exp`; the count is the amount of yang or experience |

A chance is a whole number or a decimal written with a point and up to four decimals; it is kept as whole parts of 1/10,000, so it is exact. A decimal comma (`1,67`), more than four decimals or an exponent leave the line out with a warning. A line that cannot work is left out with a warning: an item that does not exist, a count above one stack (200; 1 if the item does not stack), a chance out of range. A group with no good line, a `Vnum` that does not exist, or a `Type` that is neither, is left out. Yang is cut below the limit of 2,000,000,000.

## What opening does

1. The box is used from the bag (`ItemUseHandler`). It is refused while it is held (a write of its own in flight), or when the player cannot receive (dead, leaving).
2. **Before the roll**, two checks of the worst case, so that opening cannot be tried again and again until a small prize falls: the result that needs the most room must fit the bag (the largest item of a `special` group, every item of a `pct` one; the cell of the box itself is not counted), and the most yang a result can give must not take the player to the yang limit. Refused with a text, the box untouched.
3. The roll, then the items are staged in memory the way a quest reward is (the stacks of their kind first, the biggest first).
4. One write unit: the box goes (or loses one of its stack), the prizes are written, the yang and the experience are added and the player row is saved. All or nothing. A refused write puts back every count, the box, the yang and the experience (a level up cannot be taken back: that ends the session) and throws; an unknown outcome ends the session, as for every unit.
5. After the commit the client gets the cells, the points and a text for each prize.

## Chests and keys

A treasure chest (item type 20) opens only with its key (type 21) dragged onto it ([Goldener Schlüssel](https://de-wiki.metin2.gameforge.com/index.php/Goldener_Schl%C3%BCssel)), when the two have the same first value in the item table and it is not 0 (no number is in the code). One key and one chest go in the unit of step 4, the prize comes from the chest's group and there is no chance to fail (both: no public source). That a chest needs a key is on the public pages ([Gold Key](https://en-wiki.metin2.gameforge.com/index.php/Gold_Key), [Silver Key](https://en-wiki.metin2.gameforge.com/index.php/Silver_Key), [Gold Treasure Chest](https://en-wiki.metin2.gameforge.com/index.php/Gold_Treasure_Chest), [Silver Treasure Chest](https://en-wiki.metin2.gameforge.com/index.php/Silver_Treasure_Chest)). A double-click on a chest asks for the key and never opens it, even with a group for it; a double-click on a key never opens it as a box. A wrong key, a target that is no chest or a drag during a trade says so (the three lines: no public source). Nothing refused is spent.

## The log and the economy

`MoveReason.BoxOpened` (32). The box and every prize carry their item id, in one operation (`BeginWithLines`), so an item's trail says which box it came from. The box counts as destroyed and the prizes as made in the economy totals: a box is a source, and the meter sees it.

## Testing

Made-up groups: `SpecialItemGroupsTests` (the file, what is left out, the biggest result, and the chances counted over 200,000 openings of each kind), `ItemDropPersistenceTests.Boxes` (one unit, the log, a refused write, no room, yang over the limit), `E2E.BoxTests` (a bot opens a box).

## Not done

The leadership books: the server reads a skill book of any skill, passive ones included, by its item value; nothing in the data of the tests says what else is missing. Left until the gap is named.
