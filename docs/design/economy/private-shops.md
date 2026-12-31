# Private shops on the wire (S2-62)

The shop a player opens to sell his items (and, with the cheque system, the offline days and the search window).
The packets exist and have byte tests (`ClientPacketTests`). Opening, looking into, buying from and closing a shop are
built (`MyShopHandler`, `PrivateShop`); the offline days (`Days` must be 0), the cheque and the search packets get a
text that says they are not available (`PrivateShopNotAvailableHandler`).

## Packets

Client to server (with the trailing sequence byte):

| Header | Class | Fields | Meaning |
|---|---|---|---|
| 0x37 | `MyShopBuild` | sign (33 bytes), count (u8), days (u8), then count x `MyShopItem` | open my shop |
| 0x32/1 | `ShopBuy` (existing) | count (u8), slot (u8) | a visitor buys from the open shop |
| 0x32/0 | `ShopClose` (existing) | - | a visitor closes the shop window; the owner closes his shop |
| 0xD8 | `PrivateShopSearch` | job, mask type, mask sub, refine min/max, level min/max, yang min/max (ints), item name (25), cheque min/max (ints) | search the open shops |
| 0xD9 | `PrivateShopSearchClose` | - | close the search window |
| 0xDA | `PrivateShopSearchBuy` | slot (u8), shop pid (u32) | not used: a buy always happens at the shop (the search only shows where a shop is); refused with a text |

`MyShopItem` is 17 bytes: item id (u32), count (u8), window (u8), cell (u16) of the item in the seller's inventory,
price (u32), cheque (u32), display position (u8, the slot in the shop window, 0 to 39).

Server to client (no sequence byte):

| Header | Class | Fields | Meaning |
|---|---|---|---|
| 0x27 | `ShopSign` | vid (u32), sign (33 bytes) | the sign over a player. An empty sign takes it down |
| 0x26/0 | `ShopOpen` (existing) | vid, 40 items | the shop window of a visitor, the owner's vid in it |
| 0x26/1 | `ShopEnd` | - | the shop window closes |
| 0x26/2 | `ShopUpdateItem` | slot (u8), item (47 bytes) | a slot changed (an empty item when it sold out) |
| 0x26/3 | `ShopUpdatePrice` | yang (int) | the yang the owner holds |
| 0x26/4 | `ShopOk` | - | the purchase went through |
| 0x26/5 | `ShopNotEnoughMoney` (existing) | - | the buyer lacks yang |
| 0x26/6 | `ShopSoldOut` | - | the slot is empty |
| 0x26/7 | `ShopNoSpaceLeft` (existing) | - | the buyer's inventory is full |
| 0x26/8 | `ShopInvalidPos` | - | the slot does not exist |
| 0x26/12 | `ShopNotEnoughCheque` | - | the buyer lacks cheques |
| 0x26/13 | `ShopNotEnoughMoneyCheque` | - | the buyer lacks yang and cheques |
| 0xD9 | `PrivateShopSearchOpen` | - | opens the search window |
| 0xD8 | `PrivateShopSearchResult` | size (u16, whole packet), then 76-byte entries | the matches |

An entry of the result is the 47-byte shop item (slot in "display position"), the seller's name (25 bytes) and the
shop's pid (u32). Sub headers 9 to 11 of the shop packet (a second "sold out", the tabbed shop of NPC shops) are not
used by private shops.

## Flow

1. **Open.** The player opens the builder window (an item or a command, decided by the feature) and sends
   `MyShopBuild`. The server checks it (below). On success it creates the shop, makes the player stand still, and
   sends `ShopSign` (his vid, the sign) to everyone who sees him and to himself. On failure it sends a chat line and
   changes nothing.
2. **Visit.** A visitor clicks the owner. The client sends the click (`ClickNpc`, existing) with the owner's vid; the
   server answers with `ShopOpen` (the owner's vid and the 40 slots, with the cheque price of each).
3. **Buy.** The visitor sends `ShopBuy`. The server does everything on the tick: checks the slot, the price in yang
   and cheques, the visitor's space, moves the item, the money to the owner, writes the history entry of both,
   and answers `ShopOk` or the error packet. Then `ShopUpdateItem` to everyone who has the shop open and
   `ShopUpdatePrice` to the owner.
   **The owner's view.** The owner clicks on his own shop (`ClickNpc` with his own vid) and gets `ShopOpen` with what is left. From then each
   sale also reaches him as the same `ShopUpdateItem` the visitors get, and `ShopEnd` when the shop ends without him closing it (sold out,
   unsafe). He is not a visitor (no distance, no count of visits, no pace) and `Buy` from his own shop is refused. `ShopClose` from him closes the shop.
4. **Close.** The visitor sends `ShopClose`; the server answers `ShopEnd`. The owner closes his shop with the same
   packet (there is no chat command), or by sending a new `MyShopBuild` while his shop is open; the server sends
   `ShopEnd` to every visitor and an empty `ShopSign` to everyone in view. Nothing is given back: the items never left
   his bag, they were only held, so the unsold ones are simply free again. Closing is never limited by the pace of
   opening (`OpensPerMinute` counts openings only).
   **The silk bundle** (`PrivateShops:KeptItem`, 71049, and `MoreKeptItems`, 72007 to 72009) remembers the prices of the character's last shops; the ordinary bundle does not. When a shop has opened
   with one in the bag (not one that is for sale in it), the price of one piece of each item is kept with the character: the price asked by the count, rounded down;
   of an item that is there twice the later place counts. At most 40: the new shop's first, then those of older shops; the rest is cut. The first use of the silk
   bundle after each entry into the game sends them, a chat line of the command type each, `MyShopPriceList <item number> <price of one>`, before the command that
   opens the window (`OpenPrivateShop`); with none kept, the one line `MyShopPriceList 1 0`. The client only offers them: the prices of a shop are the ones of
   `MyShopBuild`, checked as always.
5. **Offline days.** `days` is 0 for a shop that closes when the owner leaves. A non-zero value asks for an offline
   shop (the client supports it); the server decides the allowed values (a setting) and clamps the rest.
6. **Search** (a later step). The server opens the window with `PrivateShopSearchOpen`. The player sends
   `PrivateShopSearch`; the server answers one `PrivateShopSearchResult`. The search only shows where a shop is: it
   never buys. A buy always happens at the shop, with its window open (step 3); `PrivateShopSearchBuy` is refused. The player closes the window with `PrivateShopSearchClose`.
7. **The opening.** Each time a shop opens it gets its own number on the server, and a visitor's window belongs to
   that opening. If the shop closed meanwhile (and opened again, maybe with other prices), a `ShopBuy` from the old
   window is refused with a text and nothing moves, so a buyer never pays a price they did not see: the packet of a
   buy carries no price. Prices never change inside one opening.

## Limits the server must enforce

- The sign: 32 characters at most (the packet has 33 bytes, the last is zero), printable text only: it passes the
  same cleaning as chat (`PlayerText.Clean`) and may not hold `|` (colour and link codes). Chat has no word filter
  today; if one is added, the sign must go through it too.
- `count` at most 40 (`MyShopBuild.MaxItems`; the client's own note says 39, its window has 40 slots). The reader accepts up to 240 and cuts the connection beyond that; the
  handler refuses 41 to 240. No empty shops.
- Every item: the cell holds an item of the player, in the inventory window, not equipped, not already in the shop,
  not bound or untradeable (the same rules as trade, `docs/design/economy/trades.md`); the **item id and count in the packet
  are never trusted** (use the ones at the cell; the count is at most the stack). The display position is below 40
  and unique. A price of 0 is refused, both yang and cheque at most their caps (one shop cannot make yang appear).
- The seller cannot trade, fight, move, or use items while his shop is open (opening a storage is refused too once
  the storage window checks `OwnShop`, which is part of the storage work, not of this one); he cannot open a shop while dead,
  riding, in another shop window, or in the `Game:Portals:FightSeconds` after a hit given or taken (he is told).
- A buyer needs the owner's vid in view; the slot must exist; the price is the server's, never the client's. The
  yang and the cheques are checked together; the owner's cap on yang is checked too.
- Searches: the item name at most 24 characters; the ranges are clamped; at most 100 results per answer (a design
  choice: the wire allows 862) and a delay between two searches per player (the answer is the heaviest packet of
  the feature).
- Everything is a state change of items: on the tick, history entry per item moved, persisted through the
  write-behind queue, with the shop restored or settled if the server stops (ADR-001).
