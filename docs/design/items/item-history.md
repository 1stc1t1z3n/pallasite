# Item and yang movement log

It answers two questions: where did this item come from, who held it and where did it end up; and why did this
player's yang change. Backlog item S2-48.

## The log

Two tables in the game database, append only (no code changes or deletes lines, except the retention task below). No
foreign keys: a deleted item and a deleted character keep their trail.

`ItemMovements`

| Column | Meaning |
|---|---|
| `Id` | sequence; the order of the lines is the order in which the database wrote them |
| `At` | date (UTC) of the batch that wrote it |
| `Reason` | reason (table below) |
| `OperationId` | joins the lines of one trade, upgrade, purchase or sale (empty in totals) |
| `ItemId`, `Vnum`, `PreviousVnum` | the item; the previous vnum when the item was turned into another |
| `Count`, `Events` | quantity; number of changes summed (1 in a normal line) |
| `FromPlayerId`, `ToPlayerId` | from whom and to whom; null: from the ground or from nothing / to the ground or to nowhere |
| `RelatedItemId` | the item this one was split from (a stack dropped in part: the line of whoever picks the part up points to the source stack); null in the others |

`YangMovements`: `Id`, `At`, `Reason`, `OperationId`, `PlayerId`, `Delta` (signed), `BalanceAfter`, `Events`.

Each item line says what left an owner and what reached another, so for each item and player what came in minus what
went out is what the database holds. For yang, the starting balance plus the `Delta`s is the balance in the database. A
property test checks both sums with random changes and with a first attempt refused.

## Reasons (fixed numbers, never reused)

| N | Reason | N | Reason |
|---|---|---|---|
| 0 | `Unspecified`: a flow did not say why (a test fails; in production the line is written anyway, with a warning and a counter) | 9 | `Quest` |
| 1 | `PickedUp` | 10 | `GmCommand` |
| 2 | `Dropped` | 11 | `Expired` |
| 3 | `ShopBought` | 12 | `CharacterDeleted` |
| 4 | `ShopSold` | 13 | `StackMerged` (a stack moved over another of its kind) |
| 5 | `Trade` | 14 | `Destroyed` |
| 6 | `UpgradeSuccess` (an upgrade, and a refine that succeeds) | 16 | `YangPickedUp` (as totals) |
| 7 | `UpgradeFailed` (the destroyed item) | 17 | `YangDropped` |
| 8 | `Used` (as totals; a line with the id if the item has bonuses or sockets, or is a stone, book, polymorph, costume, weapon or armor) | 18 | `PlayerCommand` |
| 19 | `StorageDeposit` (bag to the account's storage) | 20 | `StorageWithdraw` (storage to a bag) |
| 21 | `StackSplit` (part of a stack moved to a free slot) | 36 | `UpgradeKept` (a refine that failed and left the item as it was or one level down) |
| 54 | `ReturnScrollMarked` (a scroll of return took its mark or lost it; lines from before this reason have 6) | | |

`Used` as totals only holds for plain consumables: a potion, an arrow. Stones, books and items with bonuses or sockets
write a line with the id, because they are what an investigation looks for. Reason 0 is always counted
(`WriteBehindUnspecifiedMovements`) and the log carries a single warning per minute, with how many there were since the
previous one and the last one.

An item that a monster dropped has no lines before its `PickedUp`; one that a player dropped has its `Dropped` before,
because a dropped item keeps its id on the ground.

## The same commit

The log is written **in the transaction of the movement itself**, by the consumer of the write queue
(`WriteBehindQueue`, ADR-003). The consumer already reads the state of the rows it is going to write; it compares it with
each change of the batch, in the order they were made (a drop and a pickup in the same batch are two lines), and adds the
lines to the same `SaveChanges`. Either the change and its line both exist, or neither does: if the database refuses the
line it refuses the batch (dead letter, like any other refusal), and if the process dies halfway the transaction never
reached its commit. Tests: `LineRefused_TheChangeIsNotWrittenEither` (on the three providers) and
`KilledBetweenTheItemAndItsLine_NeitherIsThere`. A repeated batch writes each line once
(`RetriedBatch_WritesEachLineOnce`).

## One single point of passage

Flows do not write lines: they open a `MoveScope.Begin(MoveReason.X)` scope (`CorePluginAPI`) where they start, and the
queue keeps the reason with each change it receives inside it (a pointer; the reasons written as totals share one object,
but changing an `AsyncLocal` always allocates a little, like any change of the execution context). Whoever forgets the
scope does not lose the line: it is written with reason 0, and the tests of each flow (and the E2E) fail on a line with
reason 0. What is not a movement (changing bag slot, equipping, shortcuts) writes no line, whatever the reason. A change
of owner, of quantity, of vnum, appearing and disappearing are worked out by the consumer, not by the flow.

Flows covered (each with a test in `ItemDropPersistenceTests.Movements.cs`):

| Flow | Reason | Where |
|---|---|---|
| drop an item (part or all) and pick it up | `Dropped`, `PickedUp` | `DropItemAsync`, `PickupAsync` |
| drop and pick up yang | `YangDropped`, `YangPickedUp` | `DropGoldAsync`, `PickupAsync` |
| shop: buy, sell | `ShopBought`, `ShopSold` | `Shop.BuyAsync`, `Shop.SellAsync` |
| trade (items and yang of both sides) | `Trade` | `Trade.Complete` |
| sale in a private shop (item and yang, buyer and seller) | `PrivateShop` (22) | `PrivateShop.Buy` |
| upgrade (stone, bonus, sash) | `UpgradeSuccess` | `UseOneOnAsync` |
| refine (success, destruction, or a failure that keeps the item) | `UpgradeSuccess`, `UpgradeFailed`, `UpgradeKept` | `RefineAsync` |
| consumables and arrows | `Used` | `UseAsync`, `UseArrow` |
| quest reward and hand-in | `Quest` | `Quest.CompleteAsync`, `TakeItemAsync` |
| item destroyed by the player | `Destroyed` | `DestroyItemAsync` |
| expired item | `Expired` | `ExpireAsync` |
| GM commands (`/item`, `/gold`, `/give`, `/set`...) | `GmCommand` | `CommandManager.HandleAsync` |
| commands any player may use (`[CommandNoPermission]`) | `PlayerCommand` | `CommandManager.HandleAsync` |
| storage: check-in, check-out | `StorageDeposit`, `StorageWithdraw` | `StorageWindow` |
| deleted character | `CharacterDeleted` | `DbPlayerRepository.DeletePlayerAsync` |

`TakeItemAsync` and `DestroyItemAsync` use the scope of whoever calls them (a shop sale, a quest) and only open their own
if there is none. A plugin that gives items or yang outside these flows opens its own scope with its own reason; without
it the line is written with reason 0 (`docs/project/API-BREAKS.md`).

## Noise and volume

Not worth a line each: the yang of every monster and consumables (potions, arrows). These two reasons (`YangPickedUp`,
`Used`) are written as a **total per player, reason and vnum per minute** (`AggregateWindow`): one line with the sum, the
final balance and `Events` (how many changes). One minute because it is short enough to investigate an incident and it
cuts the lines by tens of times. The cost is that a crash loses the total of the last minute (the change of the item or
of the yang is already in the database, only the total line is missing); when the server stops, the pending totals are
written. Everything else writes one line.

Estimate (not yet built, not measured in production): a player farming for an hour produces about 100 `PickedUp` (one
per valuable item picked up), 20 from the shop, upgrades, trades and drops, 60 yang totals and 30 consumable totals, that
is **about 200 to 250 lines per player and hour** (peaks of 600). The size in the database and what it adds up to are under *Size*, below.

## Retention and reading

**The policy:** everything is kept unless whoever runs the server says otherwise (`Movements:RetentionDays`, **0 by default**: nothing is
deleted). A kept line is never changed; with a value, only whole lines older than it are removed, oldest first. The numbers below say why
the default stays: a small server does not fill its disk within a year.

With a value, the `MovementRetentionService` task deletes the oldest lines in batches of `Movements:BatchSize` (2000) every hour
(`Movements:Interval`), never in a single statement, with a pause of `Movements:Pause` (0.1 s) between two, off the tick. All the options are
in `docs/guide/configuration/game.md`. Where several processes share one database, one sweeps a batch at a time: a second one that reads the
same oldest lines finds them gone, deletes nothing and waits for its next hour.

No write looks a movement line up, so removing old ones cannot make a repeated write happen twice. The moves of guild money
(`GuildMoneyMoves`) look alike and are not: a repeated write finds its own move by id and stops there. **They are never deleted.** They are
few (deposits, withdrawals, the guild's share of a smith's fee).

Indexes for the two questions: by item `(ItemId, Id)`; by player and date `(FromPlayerId, At)` and `(ToPlayerId, At)` on
items, `(PlayerId, At)` on yang; `OperationId` to join an operation. There is no index on the date: the retention reads
the oldest lines by id (the key) and deletes the prefix that is older than the limit, so it costs the size of the batch,
never a scan (a line out of order, such as a total that opens a window, goes when the head of the table reaches it). Two
indexes fewer per line written. The migration is `AddMovementLog` on the three providers. Reading is done through
`IMovementRepository` (`GetItemTrailAsync`, `GetPlayerItemMovementsAsync`, `GetYangMovementsAsync`,
`GetItemMovementsAsync`, `GetOperationAsync`), read only, for the management API (ADR-007, "Movements and guild money"). The tables of sanctions and of the GM command log of
another item are separate, in the auth database.

### Size

Bytes a line, with its indexes:

| Database | Item line | Yang line | Used below | How it was found |
|---|---|---|---|---|
| SQLite 3.50 | 316 | 185 | 270 | measured, a million lines of each written in time order with the schema of the migration; the average is two item lines for one yang line |
| PostgreSQL | about 340 | about 220 | 300 | worked out from the column and index widths with pages about 70 % full; not measured |
| MySQL 9.7 | | | 415 | measured on 22 December 2026, 2 million lines |

Lines a player makes in an hour. **Known** (the tests of each flow): one line for each thing that happens (a pickup is one, a drop and its
pickup two, a trade one for each item and each side's yang), except yang from monsters and consumables, which are at most one line a minute
for each player and kind, so at most 60 an hour each. **Guessed** (nothing measures it, and no player has played here yet): how often a
player picks up, buys, sells and trades. The estimate is **225 lines a player and hour**, 600 at the peak.

| Players | Lines a day | Lines a year | SQLite a year | PostgreSQL a year | MySQL a year | MySQL, 90 days kept |
|---|---|---|---|---|---|---|
| 50, 6 hours a day | 68 thousand | 25 million | 7 GB | 7 GB | 10 GB | 3 GB |
| 1,000, 4 hours a day | 0.9 million | 330 million | 89 GB | 99 GB | 136 GB | 34 GB |
| 1,000 online all day (the worst case) | 5.4 million | 2,000 million | 530 GB | 590 GB | 820 GB | 200 GB |

The hours a day are guessed too. At the peak rate all the time, multiply by 2.7. The warning at `Movements:WarnRows`
(50 million lines in one table)
reaches the small server after about three years and the server of 1,000 players after about three months.

**What to do:** a small server leaves it at 0. With hundreds of players, set **90 days** before the disk asks for it: a theft or a scam is
reported in days, a copy of items shows in weeks, and it is what the logins of the backoffice are kept for. Staff commands
(`GmCommandLog:RetentionDays`) are a small table; a year is plenty if they must go at all.

### Keeping a copy first

A line deleted is gone, and only a backup has it. To keep the old lines, copy them to a table of their own before turning the retention on,
and then once a day. Create the table once and then run the copy, for `ItemMovements` and the same way for `YangMovements`.

SQLite:

```sql
-- SQLite
CREATE TABLE ItemMovementsArchive AS SELECT * FROM ItemMovements WHERE 0;
CREATE UNIQUE INDEX ItemMovementsArchiveId ON ItemMovementsArchive (Id);
INSERT INTO ItemMovementsArchive
SELECT * FROM ItemMovements AS line
WHERE line.Id > (SELECT COALESCE(MAX(Id), 0) FROM ItemMovementsArchive) - 100000
  AND line.At < datetime('now', '-1 day')
  AND NOT EXISTS (SELECT 1 FROM ItemMovementsArchive AS kept WHERE kept.Id = line.Id);
```

MySQL:

```sql
-- MySQL
CREATE TABLE ItemMovementsArchive LIKE ItemMovements;
INSERT INTO ItemMovementsArchive
SELECT * FROM ItemMovements AS line
WHERE line.Id > (SELECT COALESCE(MAX(Id), 0) FROM ItemMovementsArchive) - 100000
  AND line.At < UTC_TIMESTAMP() - INTERVAL 1 DAY
  AND NOT EXISTS (SELECT 1 FROM ItemMovementsArchive AS kept WHERE kept.Id = line.Id);
```

PostgreSQL:

```sql
-- PostgreSQL
CREATE TABLE "ItemMovementsArchive" (LIKE "ItemMovements" INCLUDING INDEXES);
INSERT INTO "ItemMovementsArchive"
SELECT * FROM "ItemMovements" AS line
WHERE line."Id" > (SELECT COALESCE(MAX("Id"), 0) FROM "ItemMovementsArchive") - 100000
  AND line."At" < now() - interval '1 day'
  AND NOT EXISTS (SELECT 1 FROM "ItemMovementsArchive" AS kept WHERE kept."Id" = line."Id");
```

On MySQL and PostgreSQL a line with a lower `Id` can be committed after lines with higher ones, so the highest `Id` of the archive is not
where the next copy starts:

- only lines written more than a day ago are copied, when nothing is still committing them;
- the copy looks again at a margin below the archive's highest `Id`. `100000` is about a day of lines of a server of 50 players: put about
  one day of your own server there (a million for 1,000 players);
- `NOT EXISTS` on the archive's unique `Id` skips what is there already, so running it again neither misses nor doubles a line.

`Movements:RetentionDays` has to be well above that one day, or lines are deleted before they are copied.

The first copy of a big table is long: do it in ranges of `Id`, or with the server stopped. The copy can then be exported and moved
off the database.

### Turning it on with a year of lines behind

**What goes:** every line older than the days set, from the first run, at the start of the server. It cannot be undone: only a backup has them. The items and the yang do not change, only
the history of how they moved.

**How fast** (22 Dec 2026, MySQL 9.7.2 in a local container with 256 MB of buffer, 2 million lines, loaded machine, the same statements by hand): a batch of 2000 takes 0.24 to 0.3 s,
so with the pause about **5000 lines a second**. An insert of the game went from 6 ms on average to 12 ms while it ran, and the slowest from 59 to 320 ms; those writes are not in the
tick. The batches touch only the oldest lines, which the game never writes. A line takes about **415 bytes** with its indexes.

After a year of 1,000 players that is about 250 million lines to leave 90 days, some 14 hours, and then 3 minutes a day.

It can be stopped at any point and goes on at the next run. MySQL uses the space again but does not give it back to the disk without an `OPTIMIZE TABLE`, which needs a stop.

## Performance

Nothing on the tick besides putting on the queue: the scope is an `AsyncLocal` and the change carries a pointer to the
reason (8 more bytes per change in the queue). The calculation and the lines belong to the consumer, in the same
transaction. The lines of a batch are added in one go (`AddRange`), not one by one. Measurement
(`Measure_TheQueueWithAndWithoutTheLogAsync`, SQLite, 3000 items and 300 players per run, 6 alternating runs, worst case:
every change makes a line, loaded machine): until committed, 0.45 s without the log against 0.9 to 1.3 s with it (2 to
2.8 times; before it was 3 to 4 times, with five indexes per table and one entity at a time). Putting on the queue stays
under 1 µs per operation. In local containers (MySQL 9.7.2 and PostgreSQL 17, the same load, loaded machine): MySQL
3.35 s without the log against 5.8 s with it (1.7 times, about 0.8 ms more per change queued); PostgreSQL 1.08 s against
1.67 s (1.6 times); SQLite 0.63 s against 1.54 s. The absolute cost on MySQL is dominated by the commit of the batch, not
by the lines.

## Drop and pickup in a cycle

A player can drop and pick up the same item `MAX_DROPS_PER_SECOND` (4) times a second: 8 lines a second, about 3 KB/s with
indexes (415 bytes per line), 12 MB an hour and 290 MB a day per account that does it without stopping. The round trips
are not merged: to do it without losing the case of someone else picking the item up, the `Dropped` line would have to
stay held in memory until it is known who picks it up, and a crash in that interval would leave the item deleted without
a line, which is what this log exists to avoid (the line is written in the same transaction as the change). Whoever does
this on purpose also does it between two accounts, and that is never merged. The cost is bounded by the drop limit; the
retention (`Movements:RetentionDays`, off by default) deletes what passes the age, and at start the server warns when a
table passes `Movements:WarnRows` lines (50 million; read from the span of the ids, never with `COUNT`). The cycle is also
a signal for security, which finds it by player and date.

## Left out

- Splitting a stack by dropping part of it: the line of the source item says the quantity that left, and the one of the
  new item (created when someone picks it up) carries `RelatedItemId` with the id of the source. A part nobody picks up
  leaves no line of its own.
- Alerts on this log (sums by type and day) come later.
- Joining two stacks by moving one over the other: the source's line (`StackMerged`) is what left it (the whole stack
  when it is emptied, with its row deleted) and the target's says what it got, with `RelatedItemId` the source. Splitting by
  moving part to a free slot (`StackSplit`): the source's line is what left, the new stack's line carries `RelatedItemId`
  with the id of the stack it came from. The sums of the lines of one operation are zero. See `docs/design/items/stacks.md`.
- `StackMerged` and `StackSplit` are written by the storage only (the stacks of a bag are not logged yet). The storage is one more owner of the item, with the id 4294967295 (`WriteBehindQueue.StorageOwner`): a deposit is two lines (bag to nothing, nothing to the storage), so for each item id the lines add up to what the bag and the storage hold.
- Pending totals are lost if the process dies without stopping (see above).
