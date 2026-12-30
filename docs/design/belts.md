# Belts (CG-09)

A later addition to the game (2013), not classic: **off** unless the realm sets `Game:Belts:Enabled`. Off, nothing of it changes: a belt of the
item table cannot be worn, as before.

Public pages: [Belt System](https://en-wiki.metin2.gameforge.com/index.php/Belt_System) and
[Linen Belt](https://en-wiki.metin2.gameforge.com/index.php/Linen_Belt) of the English Metin2 wiki.

## Wearing

| Rule | Source |
|---|---|
| A belt (item type 34) has its own equipment place, slot 26 (position 206) | the client's place; see [client-systems](client-systems.md) |
| Level, class and sex as every worn item; the applies of the item count | **our choice** |
| Upgrades are the item table's refine chain. The random bonus items give a belt nothing ([item-bonuses](item-bonuses.md)) | the item data |

## The belt's bag

16 positions from `Game:Belts:BagStart` (the client's number; default 242, to be checked against the client in use). The grade of the belt
(value 0 of the item) gives the number of open cells: `Game:Belts:Cells`, by default 0, 1, 2, 4, 6, 9, 12, 16 for grades 0 to 7. For the Linen
Belt this is the wiki's +0 to +9: 0, 1, 1, 1, 1, 2, 2, 4, 4, 6.

| Rule | Source |
|---|---|
| The cells open as a growing rectangle of the 4 x 4 grid: 0, 1, 4, 5, 2, 6, 8, 9, 10, 3, 7, 11, then the last row | **our choice**; the client has to show the same |
| In: items of type use with the subtype potion (0), potion at once (11), drink with a time (7), effect with a time (8) or antidote (12) | **our choice** (the wiki page lets any item in) |
| They are used from there, also from the quick bar (a position up to 255) | **our choice** |
| Nothing goes in by itself: a pick up, a purchase or a reward never takes a belt cell | **our choice** |
| A stack can be split into a cell and joined with one of its kind there | **our choice** |
| What lies there is not of the bag: no trade, shop, storage, market or quest takes it, and it does not fall at a death. It goes to the bag first | **our choice** |
| The belt cannot be taken off, dropped, destroyed or lost at a death while a cell holds something; a belt with fewer cells does not replace it while a cell it would close holds something | wiki (no change while items are inside); the second half is **our choice** |

A belt that ends by a time limit of its item data leaves even so; what its cells held stays there and can be taken out.

## Where belts come from

The realm's data. Upgrading is the blacksmith's refine chain. Making a belt from materials and yang, with a chance, fits a recipe of
`brewing.json` ([brewing](potion-brewing.md)): the engine has no window of its own for crafting, and no item that raises the chance. Drops
are the drop files.

Turned off again, what was worn in the belt's place or lay in its cells stays in the database, unseen, and is back when belts are on.

No new packet. A belt position is an item position like any other.
