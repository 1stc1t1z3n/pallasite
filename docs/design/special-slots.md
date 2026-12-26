# The two special equipment places

State: built. The rules come from the classic game; where a number is ours it says so.

## What goes in
- The two places are slots 7 and 8 of the equipment. They are equal: an item goes to the first if it is empty, otherwise to the second, whichever
  place the player pointed at. A third item, used from the bag, swaps with the second, which goes back to the bag. Dragging onto a full place is refused.
- An item needs the type "special item" (16) **and** the wear mark "special place". The old items that have the mark and no type, and the
  potions that have it, are not worn.
- Refused with a line: the same item as one already worn, or an item of the same **kind**. The kinds are lists written by the operator in
  `Game:Special:Kinds` (each with a `Name` and the `Items`); the shipped list is empty, because the original's data does not say which items share a kind.
  An operator who wants "all rings of experience are one kind" writes that list.
- Putting on is refused within 1.5 s (`Game:Special:PutOnAfterAttackMs`) of the player's own last attack or skill, and while transformed. Taking off is always allowed.
  Level, class, sex and the four stats are checked as for every item.

## What they do
- The bonus of a worn item is the item's own applies (the item data), as for every worn item. Nothing else is fixed in the code except these, all
  numbers of `Game:Special` with the original's as default: `AlignmentByTimeItem` (70050), `AlignmentByKillItem` (70051) and `DoubleDropItem` (70043).
- A worn item of `Game:Death:HalfLossItems` halves the experience a death takes (after the cap; not used up; the death text says the half).
- The effects of today's official game are not here. Items whose effect the classic data does not show, and the removable-gloves group item (10002), have
  no rule: `HasUniqueGroupItemEquipped` still answers no.

## Time
The clock of an item is written in its data (value 0 is the time, value 2 the clock):
- **Wearing time** (value 2 is 0, value 0 is minutes): the minutes left are in socket 2 and the seconds counted of the running minute in socket 1, written when the
  item is made. They count only while the item is worn and the player is in the game (on the tick, one second at a time, no allocation). The client
  gets the item again once a minute.
- **Real time** (value 2 is not 0, value 0 is seconds): the end is in socket 2, written the first time the server sees the item; it counts in the bag, worn, and offline.
  (Items of the other real-time kinds, with a limit of their own in the item data, keep the clock they already had.)
- The time travels with the item (sockets): trading, storing, selling or dropping it changes nothing.
- Saving: the row of a worn item on the wearing clock is queued every `Game:Special:SaveMinutes` (10) minutes and in the unit of the logout; not once a minute. A crash
  loses at most those minutes. Another session of the same character cannot write: the rows go with the session number.
- Ours, not the classic's: a line five minutes before the end (`Game:Special:WarnMinutes`) and a line at the end. The classic game says nothing.
- The end: the row is deleted first, then the item leaves the place or the bag, with the effect.

## Not done
- Items in the storage do not count their real time until they come out (the same as every item with a duration here).
- The item shop's "status" versions (a bought effect without an item) are a separate piece, as are the mounts and the lovers' items.
