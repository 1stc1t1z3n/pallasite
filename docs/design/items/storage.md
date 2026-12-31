# Storage on the wire (S2-60)

The safebox and the item shop storage ("mall") as the client speaks them. This is the wire only: who sends what, in
which order and with which limits, so the gameplay engineer can write the handlers. The packets exist and have byte
tests (`ClientPacketTests`); the three safebox packets are handled (see "What the server does" below); the mall packet still gets one
"not available yet" text (`MallNotAvailableHandler`).

## Packets

Client to server (all with the trailing sequence byte):

| Header | Class | Fields | Meaning |
|---|---|---|---|
| 0x46 | `SafeboxCheckin` | storage slot (u8), window (u8), cell (u16) | the item at the inventory cell goes to the safebox slot |
| 0x47 | `SafeboxCheckout` | storage slot (u8), window (u8), cell (u16) | the item at the safebox slot goes to the inventory cell |
| 0x4D | `SafeboxItemMove` | from (window, cell), to (window, cell), count (u8) | an item moves inside the safebox; the cells are safebox slots |
| 0x45 | `MallCheckout` | mall slot (u8), window (u8), cell (u16) | the item at the mall slot goes to the inventory cell (items come into the mall from outside, there is no check-in) |

Server to client (no sequence byte):

| Header | Class | Fields | Meaning |
|---|---|---|---|
| 0x58 | `SafeboxSize` | window size (u8) | opens the safebox window |
| 0x55 | `SafeboxSetItem` | window (u8), cell (u16), then the item as `SetItem` (51 bytes in all) | the slot now holds this item |
| 0x56 | `SafeboxDelItem` | cell (u8) | the slot is empty |
| 0x54 | `SafeboxMoneyChange` | yang (u32) | yang in the safebox, shown in its window |
| 0x57 | `SafeboxWrongPassword` | - | the password was wrong |
| 0x7A | `MallOpen` | window size (u8) | opens the mall window |
| 0x80 | `MallSetItem` | as `SafeboxSetItem` | the mall slot now holds this item |
| 0x81 | `MallDelItem` | cell (u8) | the mall slot is empty |

The slots of one page are 5 x 9 (45) in the client's window. How the client turns the window size byte into pages is
not settled by the wire alone: the classic game sends a small number (no public source); check it with a real client.
The window byte of `SafeboxSetItem` and `MallSetItem` is not read by the client (only the cell is).

## Flow

1. The player talks to the storage NPC. The server asks the client for the password with a command line the client
   reads from the server (the client's command packet; check that the server defines it before this step, and read
   the exact command text in the client's scripts).
2. The client sends the password as a **chat packet** (`ChatIncoming`) with the text `/safebox_password <password>`
   (mall: `/mall_password <password>`). The command handler checks it.
3. Wrong password: `SafeboxWrongPassword`, nothing else, and the dialog stays closed.
   Right password: `SafeboxSize`, then one `SafeboxSetItem` per stored item, then `SafeboxMoneyChange`. For the
   mall: `MallOpen`, then one `MallSetItem` per item.
4. While open, the client sends 0x46, 0x47, 0x4D (mall: 0x45). The server answers each with the change it made:
   `SafeboxDelItem` / `SafeboxSetItem` for the safebox, and the inventory packets the client already knows
   (`SetItem` and the packet that clears a slot) for the inventory. A refused move answers with nothing (the client did not change its
   window either) or with a chat line.
5. Closing: the client sends the chat command `/safebox_close` (mall: `/mall_close`); the server forgets the open
   state. A player who moves away, dies or disconnects closes it too.
6. Changing the password: the chat command `/safebox_change_password <old> <new>`.

The client build we target has the "yang to and from the safebox" packet switched off (its function asserts), so
yang does not move through packets of this feature; `SafeboxMoneyChange` only updates the display.

## Limits the server must enforce

- Never trust the client: the item is the one the server has at that cell, not anything the packet says. The packets
  carry positions only.
- The window byte of 0x46 and 0x47 must be the inventory (1) and the cell inside it; the storage slot must be below
  the size the player has. A slot that is taken refuses a
  check-in; a slot that is empty refuses a check-out.
- 0x4D: both cells are safebox slots below the size; a count above the stack is refused; moving a stack onto
  another of the same item merges up to the stack limit.
- Items that cannot be stored (the item's anti-flags) are refused on check-in.
- Only one storage window at a time, and none while trading, in a private shop or dead.
- The password is stored hashed, never in a log; wrong guesses are rate limited per account (the packet limits of
  S2-35 count packets, not wrong passwords).
- Check-in, check-out and moves are changes of item state: they go through the tick and the write-behind queue
  (ADR-001), with the item history entry of `docs/design/items/item-history.md`.

## What the server does (S2-60)

The three safebox packets are handled by `StorageHandlers` and the rules live in `StorageWindow` (one per player).
`MallCheckout` still answers "not available yet". The window byte of `SafeboxSize` is **rows**: 9 per page, 1 page by
default and 3 at most (so 9, 18 or 27; the client shows pages = rows / 9). The slot is `page x 45 + cell`.

- **Per account.** The rows are keyed by the account id (`AccountStorages`, `StorageItems`; no foreign keys: the account
  lives in the auth database). Any character of the account sees the same items. There is no kingdom rule: the same
  storage is shared by the whole account.
- **Opening.** The storekeeper NPCs (vnum 9005 and 20007, `StorageQuest`) ask "Open the storage"; the
  server sends the client command `ShowMeSafeboxPassword`, and the client answers with `/safebox_password <password>`.
  The window opens only on the right password. One window per account at a time, also across core processes: a lock per account in the shared cache (`storage:lock:<account>`, SET if absent, owner token, 60 s expiry renewed every 20 s while the window is open, released only by its owner); a second character, here or on another core, is refused with a
  text, and none while trading, in a shop, in the sash window, dead or with a trade write in flight.
- **Distance.** Checked on every action (1100 units: the client closes its own window at 1000, the rest is a margin for lag).
- **Password.** 1 to 6 printable characters without spaces (what the client's dialog takes). A new storage has the
  original's default password, `000000`: the original client cannot ask a player to choose one on first opening, and the
  player changes it in the window (`/safebox_change_password <old> <new>`). Stored as a salted PBKDF2-SHA256 hash,
  compared in constant time, never in clear and never in a log: the lines `/safebox_*` are taken in
  `ChatIncomingHandler` before the command parser. 5 wrong passwords (also a wrong old password when changing it) lock the
  account's storage for 5 minutes; the count and the lock are in the database, so a relog or a restart does not reset
  them. Every wrong password answers `SafeboxWrongPassword` and nothing else. The count goes up with one atomic update in the database (two cores cannot lose a try); an empty `/safebox_password` line is a cancel of the dialog, not a try.
- **Conditional writes.** The lock alone is not trusted. Every unit that moves rows says what it read: a withdraw or a move fails if the storage row is no longer there with the count and cell it was read with, a deposit if the bag row is not, and a cell taken meanwhile refuses the unit. The whole unit is refused (`StorageConflictException`), the window closes, the storage reopens from the database and the player gets a text; nothing is half written. A commit whose outcome is not known (`WriteOutcomeUnknownException`) closes the window and leaves memory alone. Everything that can fail in memory is checked before the unit opens: a unit that is disposed without its commit still queues its rows.
- **Closing.** `/safebox_close` is answered with the client command `CloseSafebox` (the client closes its window only
  then). The server closes it by itself on death, warp, logout, and when a trade or a shop starts (those refuse to
  start while it is open).
- **Check-in** (0x46): the window must be the inventory and the cell inside the bag (not the equipment); the item is the
  one the server has there; an item with something in flight (use, sale, trade, expiry) is refused; items with the
  storage anti-flag are refused with a text; the slot must be below the size and free for all the rows of the item
  (items are 1 to 3 rows tall). No yang moves (the client never sends it); `SafeboxMoneyChange` always says 0.
- **Check-out** (0x47): the slot must hold an item whose top cell it is; the bag cell must be inside the bag and free for
  all its rows.
- **Move** (0x4D): inside the storage, both cells below the size. To an empty cell the item moves whole, or part of a
  stackable item splits (a new item id); onto the same item (stackable) it merges up to 200. Anything else is refused.
- **Database first.** A check-in is one write unit (delete of the bag row and insert of the storage row), a check-out the
  opposite one, a move one unit of storage rows. Memory and the client change only after the unit is committed; a refused
  unit changes nothing. One action at a time per player; the item is marked as in flight while its write waits.
  A window closed while a write waits still ends consistent: the rows decide.
- **History.** A check-in writes one line `StorageDeposit` (bag owner to nobody) and a check-out one `StorageWithdraw`
  (nobody to the new owner), like any other move (`item-history.md`). Moves inside the storage write no line: the item does not change hands.
  A split makes a new item id inside the storage; its first line is the withdraw.
- **Tests.** `ItemDropPersistenceTests.Storage.cs` (one test per rule, and a property test: bag plus storage always
  equals what went in, with a refusing database and a window closed in the middle of a write) and the E2E
  `StorageTests`.
