# Stacks of the bag

What the bag does with items that stack, as the original: joining a new item to the stacks of its kind, joining and
splitting by moving. The code is in `PlayerEntity.Stacks.cs` (the flows) and `Inventory.cs` (which stacks, how much).

## Which items stack

An item stacks when its proto has the stackable flag (bit 2 of `Flags`) and the item
itself has nothing of its own: no socket and no bonus (a timed item keeps its clock in a socket, so it never stacks).
Two stacks join only when they are of the same item. The most a stack holds is 200 (`Inventory.MaxStack`, as in the
original).

## A new item

`PlayerEntity.StoreAsync(item, allOrNothing)` is the one door for an item that is new to the bag. It fills the stacks of
its kind first, in slot order, up to the maximum, then puts what is left in the first free slot of its size.

| Where it is used | Mode |
|---|---|
| pickup from the ground | what fits: the rest stays on the ground, the message says so (`PickedUpPartly`), as the original, whose pickup joins first and only then looks for a slot |
| shop purchase, quest reward, GM `/item` and `/give` | all or nothing: if it does not all fit nothing is stored, nothing is charged |
| trade | not stacked: the items arrive as they are and take free slots (the original does the same) |
| unequipping, moving | not applicable: an existing item is moved, not stored |

A stack that is held (a write in flight, a trade, the sash window, expired) is never joined.

## Moving

`ItemMove` carries a count. In the bag (inventory window on both sides):

- over a stack of the same kind: joins up to the maximum (`count` 0 or larger than the stack: all of it); what does not
  fit stays; a full target moves nothing; a stack emptied by the join disappears and its slot is free;
- a count smaller than the stack to a free slot: splits it, the new stack is the same plain item;
- anything else is the plain move (the whole stack, a swap with an item that does not join is refused as before).

## Guarantees

- Each join, split and store is one write unit that is committed before memory, client and cache follow
  (`BeginCommitUnit` + `CommitAsync`). The database has all of it or none; a refusal (dead letter) puts every count back and
  throws `DeadLetterException`; the caller then does nothing.
- **One rule when the write fails** (store, join and split alike, `PlayerEntity.WriteWasNotDone`): the counts go back when
  nothing was written, that is when the exception came before the commit was asked for (the unit is dropped, see below) or
  the commit was refused (`DeadLetterException`) or the queue stopped (`WriteBehindStoppedException`). Any other failure of
  the commit is an unknown outcome: nothing is put back, the error is logged and the session ends, so the next login reads
  what the database has. A store inside a bigger unit (a shop purchase) leaves the rule to the flow that owns the unit.
- **The unit is dropped when it is left without a commit.** `BeginWriteUnit` queues what it holds at Dispose, committed or
  not (the flows that never commit rely on it); `BeginCommitUnit` queues only through `CommitAsync` (queued and awaited) and drops the rows
  otherwise, so a flow that puts its memory back never leaves the rows behind. When a unit is dropped after the slot was
  taken, the item is taken out of the bag (asked of the inventory itself: a cache step after the write may have left it
  there) and the cache entry written before the commit is forgotten too. Used by the three flows here, the quest reward,
  `UseOneOnAsync`, `UseAsync` and `RefineAsync` (they put their counts back on any exception, so the rows must not stay
  behind). The others keep `BeginWriteUnit` because they never put memory back for an exception, so the rows must follow
  the memory: the shop sale and purchase (memory is the truth, the gold follows what left or entered the bag), the equipment
  swap of `ItemUseHandler` (undone only for a refusal), the logout save of `PlayerEntity` (a snapshot of memory, nothing to
  put back) and the guild founding (one queued row, no exit between the charge and the commit that the catch blocks do not
  already cover).
- **The slot is taken first**: a store or a split takes its free slot in the same stretch as the check (no `await` between),
  before any row is queued, so another packet cannot take it while the rows are saved. A purchase therefore never ends
  partial: it fits whole or nothing is charged.
- **Room is computed in `int`**: a stack at or above 200 (an old stack, one from a command) is full; it never wraps into a
  big room and a source above 200 only fills what the target has room for.
- The pickup, join and store lines carry the id of the source in `RelatedItemId` (the item taken from the ground, the
  stack moved), so the sums by item id can be rebuilt from the log; the property test does it.
- The items involved are held (`Inventory.Mark`) from the start to the decision: nothing else moves, uses, sells or drops
  them meanwhile. A trade or a shop that holds an item stops the join before it starts.
- The movement log keeps its sums (`item-history.md`): a join is `StackMerged`, a split `StackSplit`, a pickup stays
  `PickedUp`.

## Tests

`ItemDropPersistenceTests.Stacks.cs` (tables of cases, the log, refusals by the database, a property test of random moves
whose total per item never changes, whose database equals the memory and whose log rebuilds the sums by item id) and `E2E/Items/StackTests.cs` (a bot that picks up,
splits and joins).

## For the other branches that touch the bag

- A new item that should stack: `PlayerEntity.StoreAsync(item, allOrNothing)` (or `PlayerEntity.GiveAsync(player, item)`
  for any player), inside the flow's `MoveScope`. Do not call `Inventory.PlaceItemAsync` for it.
- Several items in one in-memory step decided before a write (a reward): `Inventory.TryStageStore(item, joins)`; queue the
  returned stacks and the items that kept a count.
- A stack that moves: `JoinStacksAsync` and `SplitStackAsync`; the safe or a private shop that takes part of a stack out
  uses `SplitStackAsync`-style rows: save the source with the lower count and the new item in one unit, with
  `MoveScope.Begin(MoveReason.StackSplit, source.Id)` for the new one.
- To know if two stacks join: `Inventory.CanJoin(a, b)`; to know if an item stacks: `Inventory.CanStack(item)`.
