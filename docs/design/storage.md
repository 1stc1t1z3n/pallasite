# Storage on the wire (S2-60)

The safebox and the item shop storage ("mall") as the client speaks them. This is the wire only: who sends what, in
which order and with which limits, so the gameplay engineer can write the handlers. The packets exist and have byte
tests (`ClientPacketTests`); until the feature is built the three client packets of it get one "not available yet"
text (`StorageNotAvailableHandler`). Take them out of that class when you add the real handler.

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
not settled by the wire alone: send what the original server sends (a small number) and check it with a real client.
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
  (ADR-001), with the item history entry of `docs/design/item-history.md`.
