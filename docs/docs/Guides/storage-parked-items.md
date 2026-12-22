# Storage items parked by the cell index

The migration `AddStorageCellIndex` makes the cell of a storage item unique (one item for each top cell, for each account). A database that
already had two items in one cell is **not** refused: the older item keeps the cell, and each other item is parked at a cell outside the
grid, numbered from 1,000,001 up (one for each such item of the account). Nothing is deleted. The window does not show a parked item,
because it does not fit the 135 cells of the grid.

Every start of the game server writes one warning while any are left:

```
N storage items are parked outside the grid (cell 1000001 and up) and are not shown to the players
```

## Find them

```sql
SELECT "Id", "AccountId", "Position", "ItemId", "Count", "CreatedAt"
FROM "StorageItems"
WHERE "Position" >= 1000001
ORDER BY "AccountId", "Position";
```

(On MySQL use backticks instead of double quotes.)

## Move one back

Pick a free top cell of that account, with the player's storage closed (a player who has it open holds the account's lock; check that the
account is not online). The cells of the first page are 0 to 44, five to a row; an item two or three cells tall also needs the cells below its
top cell (cell + 5, cell + 10) free.

```sql
-- the cells the account uses
SELECT "Position" FROM "StorageItems" WHERE "AccountId" = '<account>' AND "Position" < 1000001 ORDER BY "Position";

UPDATE "StorageItems" SET "Position" = <free cell> WHERE "Id" = '<item id>';
```

The unique index refuses a cell that is taken. If the account has no free cell, leave the item parked and tell the player; it is kept.
