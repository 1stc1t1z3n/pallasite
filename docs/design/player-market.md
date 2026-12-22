# Player market

Players sell and buy items from any map, without a shop and without the other player being in the game. This document has
the rules and the first five steps (ME1 to ME5). After ME5 there is a market that works with the original client on one
game process. Not built yet.

It stands on what exists: [private shops](private-shops.md), [storage](storage.md), [stacks](stacks.md),
[trades](trades.md), the [item history](item-history.md) and the write queue ([ADR-003](../plan/ADR-003-write-behind.md)).

## Two ways to sell

| | Market | Private shop (exists) |
|---|---|---|
| Where one sells | any map | on foot, in the safe zone of a village (ME1) |
| The seller has to be playing | no | yes, and stand there |
| Where one buys | any map | at the shop |
| Items | 20 per account | 40 per shop |
| Fee | 5 % | none |
| The yang arrives | in the market box | at once, in the hand |

The private shop stays as it is built. It has no fee so that there is a reason to stand in the village.

## Words

- **Listing:** one stack on sale, with one price for all of it and a **number** that is never used again.
- **Box:** what waits to be collected, one per account: items bought without room in the bag, items that came back, and yang.
- **Hold:** a listing kept for one purchase (or one withdrawal) while it is being finished.

---

## Rules

### Selling
1. What can be listed: an item of the bag that may be traded. Not worn, not held (`IsHeld`), without the anti-flags `GIVE`
   and `MYSHOP`, without a running clock.
2. The whole stack is one listing and is bought whole.
3. The price is in yang, from 100 to 1,999,999,999, for the whole stack. **It never changes.** Another price is another
   listing, with another number.
4. The duration is 24 or 72 hours.
5. **The item leaves the bag.** One write unit deletes its row in the bag and creates the listing, with the same item id,
   as the storage does. An item is in one place only.
6. **The first 60 seconds** only the seller sees the listing. Withdrawn in that time, the listing fee is given back. Then
   everybody sees it at the same moment.
7. At most 20 listings per account, 40 new ones in a day, and 40 things in listings and box together, so that the market
   is not a second storage.

### How a listing ends

| End | The item | The seller |
|---|---|---|
| sold | to the buyer: bag, or box without room | the price less the sale fee, in the box |
| withdrawn by the seller, at any time | to the bag, or box without room | the listing fee is lost, except in the first 60 seconds |
| the time is over | to the box | told by a text, at once or on the next login |
| taken down by the staff, or the account is banned | to the box | the box is shut while a ban lasts |

### The box
1. One per account, like the storage. Any character of the account collects.
2. Nothing in it expires. With 40 things in listings and box, nothing new can be listed, and nothing can be bought without
   room in the bag.
3. The yang is one number. A collection takes as much as the character may hold (below 2,000,000,000); the rest stays.
4. **The yang of a sale never goes straight to the seller**, also when the seller is playing. The yang of a character is
   kept in the memory of one process and written whole; a write from another process would be lost or would overwrite it.
   The box is added to in the database, and only the seller's own session takes from it.

### Buying
1. The buyer sends the number of the listing, and the price when the packet can carry it. A number that is not on sale, or a price that is
   not the one of that listing, is refused and nothing moves. One number has one price for ever, so **the price shown is
   the price paid**.
2. The item goes to the bag as it is, in a free slot (it is not stacked, as in a trade), or to the box without room.
3. The buyer pays exactly the price. Nobody buys from their own account.

### Fee
5 % in all, destroyed: **1 % when listing** and **4 % when it sells**, each rounded up. The seller sees both before
confirming. These are the default values, and they are settings.

The study in [game-loop-and-balance.md](game-loop-and-balance.md) asks for 3 % on shops. This is 5 because selling from
anywhere is worth more, and because a private shop without a fee keeps an advantage. With 200 players for 3 hours a day,
about 60 million yang a day are left over; if that changes hands once, 5 % destroys 3 million. It helps, but upgrading and
the sash are the sinks that hold the prices. The part paid in advance keeps out listings at absurd prices.

### Where it is not allowed
*Looking* is searching. *Acting* is listing, withdrawing, buying and collecting.

| Situation | Look | Act | Why |
|---|---|---|---|
| a hit given or taken in the last 10 seconds | yes | no | otherwise the bag never ends in a fight |
| a duel being fought | no | no | what one brings is what counts |
| dead | yes | no | a dead character moves nothing |
| trade, own private shop, somebody else's shop, storage, upgrade window, sash window or a dialogue open | yes | no | two windows that move the same bag are how items are doubled |
| warping or leaving | no | no | the character is being saved |
| another action of the market not finished | yes | no | one at a time |

Guild wars, dungeons and arenas do not exist yet. Each one adds its own line to the same question when it is built.
Everything else is allowed: any map, mounted, in a party.

### Limits against programs
A program is always faster than a person, so the limits make it earn little; they do not try to be faster than it.

| Limit | Default |
|---|---|
| level to list and to buy | 20 |
| purchases per account and day | 30 |
| time between two purchases | 2 s |
| searches per character | 1 every 2 s, 20 a minute, 300 an hour |
| holds without a purchase | 5 in an hour, then 10 minutes without buying |

"Newest first" is not an order of the search: it would serve almost only programs. The day changes at 06:00 Lisbon time,
like the quests.

---

## Two buyers at the same moment

They can be on two processes, so the database decides. A purchase has three parts:

1. **Hold**, outside the tick, in a short transaction of its own, not through the write queue: one conditional `UPDATE`
   that sets the hold for this purchase (a `Guid`) for 60 seconds, only if the listing is open. One row changed: this
   buyer has it. No row: somebody was faster, the player gets a text and nothing else happens.
2. **Pay**, on the tick: everything is checked again (place, yang, room, limits), because the world moved during the
   wait. If it cannot be done, the hold is let go. If it can, the yang leaves and the item enters in memory, both marked
   as in a trade until the database answers, and one write unit is queued.
3. **Seal**, that unit: the listing is sold *if it is still held by this purchase*, the row of the buyer, the item, the
   yang of the box of the seller, the line of the sale and the history. All of it or nothing.

- **Open** means: `Open`, or `Held` with the hold expired; and the end not reached; and the first 60 seconds over (or the
  asker is the seller, for a withdrawal). A hold that is forgotten opens by itself, no job needed.
- **Why a hold and not one conditional unit.** A refused unit goes to the dead letter and ends the session of its players
  (ADR-003, point 6). That is right for an error and wrong for "somebody was faster". The hold keeps the normal case away
  from the queue.
- If the database takes longer than the hold and another buyer takes the listing, the seal of the first one changes no row
  and the unit is refused: that session ends and the next login reads the database. Nothing is doubled.
- **Withdrawing uses the same hold**, so a withdrawal and a purchase at the same moment have one winner.
- A crash before the seal leaves everything as it was; after it, everything is done.

---

## Data

`MarketListings`

| Column | Meaning |
|---|---|
| `Number` | u32, given by the database, never used again (also in SQLite, where that has to be asked for) |
| item columns | the same as `StorageItems`, with the item id |
| `Price`, `ListingFee` | |
| `SellerAccountId`, `SellerPlayerId`, `SellerName` | the name as shown |
| `VisibleAt`, `EndsAt` | UTC |
| `State` | `Open`, `Held`, `Box` |
| `HeldBy`, `HeldUntil` | the purchase or the withdrawal |
| `OwnerAccountId`, `BoxReason` | who collects a row in the box, and why it is there: bought, ended, withdrawn, taken down |

A thing in the box is the **same row** in another state: buying without room and coming back move no item. The row is
deleted when it is collected. Indexes: state and end; owner; seller.

`MarketBalances`: account id, yang. Changed only by adding and taking (`+x`, `-x where the balance is enough`), never
written whole.

`MarketSales`: when, vnum, count, price, fees, seller and buyer accounts, market or private shop. One row per sale, written in
the unit of the sale. **Private shops write here too**, so that prices and statistics have one source.

No foreign keys to the account, which lives in the auth database, as in the storage. The new tables need migrations for the
three providers.

**Clock.** The clock of the database is used for holds and ends, so that two processes agree. The time in which the server is
stopped counts.

**Item history.** New reasons, with the next free numbers when each step is merged: listed, withdrawn or came back, bought
on the market, collected (yang), listing fee. An item goes from the player to nobody and from nobody to the player, as in the
storage. The rows in the box write their line when they are collected.

**Settings** (`Game:Market`): `Enabled` (false until ME4), `MinLevel` 20, `MaxListings` 20, `MaxListingsPerDay` 40, `MaxTogether` 40,
`Hours` [24, 72], `HiddenSeconds` 60, `ListingFeePercent` 1, `SaleFeePercent` 4, `HoldSeconds` 60, `PurchasesPerDay` 30,
`FightSeconds` 10, and the limits of the search. The counters of a day live in the shared cache, with an expiry; if the cache is
lost they start again, which is accepted.

---

## The original client

| | How |
|---|---|
| open the search | the command `/market`, or an NPC: the server sends `PrivateShopSearchOpen` (0xD9) |
| search | `PrivateShopSearch` (0xD8), answered with `PrivateShopSearchResult`: the name of the seller, and the **number of the listing** in the field of the shop id |
| buy | `PrivateShopSearchBuy` (0xDA) with that number. The packet has no price, and needs none. The number has to be in the last result this player got. **Today every 0xDA is refused; [private-shops.md](private-shops.md) changes with ME5** |
| confirm | that window does not ask. For a price of 1,000,000 or more the first request gets a text, and the same request within 20 seconds buys |
| sell | the window of the private shop with days: `MyShopBuild` (0x37) with `Days` 1 or 3 lists each item with its price. All of them or none, in one write unit. `Days` 0 opens a private shop, as today; any other value is refused with a text. Also `/market_sell <cell> <price> <days>` |
| own listings | `/market_sales`, `/market_withdraw <number>` |
| box | `/market_box`, `/market_collect` (all) or `/market_collect <number>` |

To confirm with the real client: that the search window opens without a special item in the bag; what it shows after a 0xDA
that is answered with a text and a new result; that the window of the private shop opens outside a village, and what it puts
in the byte of the days.

---

## Steps

One PR each. ME2, ME3 and ME5 need the security review, ME2 and ME3 also the one of persistence.

### ME1 - Where a private shop may open (S)
Depends on nothing new.
- Only in the safe zone (`NON_PVP`) of the villages, at least 200 units from an NPC and another shop, from level 15
  (`Game:PrivateShops`).
- A shop that is open when a setting changes goes on.
- Tests: refused outside, too near and below the level, with a text each; allowed at 200.

### ME2 - Listing, withdrawing, ending, collecting items (M)
Depends on the storage (S2-60): columns, units "delete here, insert there", property test.
- The tables, their migrations and the repository. The write queue learns: insert a listing, change its state if it is held by
  an id, delete it, add to a balance.
- `/market_sell`, `/market_sales`, `/market_withdraw`, `/market_box`, `/market_collect` for items. Behind `Enabled`.
- The hold (first used by the withdrawal), and a job that moves what has ended to the box, every minute, in small batches.
- The listing fee, and giving it back in the first 60 seconds. Yang that the character may no longer hold goes to the box.
- Every flow uses `BeginCommitUnit`: database first, then memory and client.
- Nobody can buy yet.

### ME3 - Buying (M)
Depends on ME2.
- Hold, pay, seal. The balance of the seller, the sale fee, `MarketSales` (also from private shops), collecting yang.
- The metric `YangDestroyed` with `shop_tax`.
- `/market_buy <number> <price>`, for the tests and until ME5.
- Texts for the seller: at once if the seller is on this process, and a summary on login.

### ME4 - Where not, and the limits (S)
Depends on ME3.
- One question, "may this player use the market now, and if not, why", with the table above. It starts from `CanStartTrade` and
  adds the fight, the duel and the market's own action in progress. It is asked when the request arrives **and again on the tick
  after the hold**.
- Level, purchases and listings per day, waits, holds without a purchase.
- After this step `Enabled` may be true.

### ME5 - Search and the packets of the original client (M)
Depends on ME3; `Enabled` in production needs ME4.
- An immutable copy in memory of what is on sale, loaded at the start and changed after each commit. **The search reads the
  copy outside the tick and never touches the world.** What it shows may be old; the hold decides.
- Filters of the packet: class, type, upgrade, level, price, beginning of the name (without accents and capitals, at least
  3 letters without another filter). Ranges are clamped. A cheque above 0 finds nothing. At most 100 results, the lowest price **per unit** first, and
  a text when there are more.
- 0xD8, 0xD9, 0xDA and the days of 0x37, as in the table above.
- One process: listings made on another one are seen after a reload every 60 seconds. News between processes is a later step.

### Later
News between processes through the shared cache; private shops in the same search, with their place; a usual price for each
item, and a question when a price is far from it; packets with more fields for clients that support them; pages for the staff
and for a website. Auctions, buy orders and buying part of a stack are not planned.

---

## Texts

In `Texts`, in both languages.

| Id | Portuguese | English |
|---|---|---|
| `market.listed` | {0} está à venda por {1} yang, durante {2} horas. Podes retirar sem custo no primeiro minuto. | {0} is on sale for {1} yang, for {2} hours. Free to withdraw in the first minute. |
| `market.fee` | Taxa de anúncio: {0} yang. Se vender, recebes {1}. | Listing fee: {0} yang. If it sells, you receive {1}. |
| `market.withdrawn` | {0} saiu do mercado. | {0} is off the market. |
| `market.ended` | Acabou o prazo de {0}. Está na Caixa do Mercado. | The time of {0} is over. It is in the Market Box. |
| `market.sold` | Vendeste {0} por {1} yang. Tens {2} yang na Caixa do Mercado. | You sold {0} for {1} yang. You have {2} yang in the Market Box. |
| `market.while-away` | Enquanto estiveste fora, vendeste {0} itens. Tens {1} yang na Caixa do Mercado. | While you were away you sold {0} items. You have {1} yang in the Market Box. |
| `market.bought` | Compraste {0} por {1} yang. | You bought {0} for {1} yang. |
| `market.bought-box` | Compraste {0}. Não tinhas espaço no inventário: está na Caixa do Mercado. | You bought {0}. You had no space in the inventory: it is in the Market Box. |
| `market.too-late` | Outra pessoa foi mais rápida. Não pagaste nada. | Somebody was faster. You paid nothing. |
| `market.gone` | Este item já não está à venda por esse preço. Procura outra vez. | This item is no longer on sale at that price. Search again. |
| `market.confirm` | {0} por {1} yang. Carrega outra vez para confirmar. | {0} for {1} yang. Press again to confirm. |
| `market.own` | Não podes comprar o que é teu. | You cannot buy what is yours. |
| `market.no-yang` | Não tens yang suficiente. | You do not have enough yang. |
| `market.item` | Este item não pode ser vendido no mercado. | This item cannot be sold on the market. |
| `market.price` | O preço tem de estar entre {0} e {1} yang. | The price must be between {0} and {1} yang. |
| `market.days` | Um item fica à venda 1 ou 3 dias. | An item stays on sale for 1 or 3 days. |
| `market.fighting` | Não podes usar o mercado em combate. Espera {0} segundos. | You cannot use the market in a fight. Wait {0} seconds. |
| `market.duel` | Não podes usar o mercado num duelo. | You cannot use the market in a duel. |
| `market.dead` | Não podes usar o mercado enquanto estás morto. | You cannot use the market while you are dead. |
| `market.window` | Fecha primeiro a outra janela. | Close the other window first. |
| `market.busy` | O pedido anterior ainda não acabou. | The previous request has not finished yet. |
| `market.level` | O mercado abre-se a partir do nível {0}. | The market opens from level {0}. |
| `market.full` | Já tens {0} itens à venda ou por receber. | You already have {0} items on sale or to collect. |
| `market.day` | Chegaste ao limite de hoje. Recomeça às 06:00. | You have reached today's limit. It starts again at 06:00. |
| `market.wait` | Espera {0} segundos. | Wait {0} seconds. |
| `market.space` | Não tens espaço no inventário. | You have no space in the inventory. |
| `market.collected` | Recebeste {0} yang da Caixa do Mercado. | You collected {0} yang from the Market Box. |
| `market.none` | Ninguém está a vender isso agora. | Nobody is selling that now. |
| `market.more` | Há mais resultados. Usa mais filtros. | There are more results. Use more filters. |
| `market.closed` | O mercado está fechado por uns momentos. | The market is closed for a moment. |

Messages never say how much yang the other player has, who bought, or whether the seller is playing.

---

## Tests

Bots and a fake clock, except where the database itself is tested. Two processes means two game servers on one database.

**Private shop (ME1).** As in the step.

**Listing (ME2)**
1. In a map with monsters, A lists a sword at 1,000,000: it leaves the bag, 10,000 yang are paid, one listing with the same item id. A leaves the
   game: the listing goes on.
2. Withdrawn at second 50: the item and the 10,000 are back. At second 70: only the item.
3. The time ends: in the box, one text. The job run twice changes nothing.
4. Refused, with nothing charged: worn, held, forbidden or timed item; price 99; the 21st listing; the 41st thing with the box; an empty cell.
5. The database refuses the unit: item and yang as before, no listing.
6. Two characters of the account cannot collect the same row: the second finds nothing.

**Buying (ME3)**
7. B, on another map, buys: pays 1,000,000 and has the sword. A has 960,000 in the box. 50,000 were destroyed in all.
8. The same with A and B on two processes.
9. 20 buyers on two processes want the same listing at the same moment, 200 times: one buyer, 19 texts, no session ends, the yang adds up.
10. Buying and withdrawing at the same moment, 200 times: one winner.
11. A wrong price, a number that has ended, one in its first 60 seconds, one's own listing: refused.
12. Bag full: to the box. Bag full and 40 things: refused before the hold.
13. B leaves between hold and pay: 60 seconds later C buys. B leaves after pay: on the next login the item is there and paid.
14. The process is killed in each of the three parts: everything or nothing, and no hold lasts more than 60 seconds.
15. A hold that expired and was taken by another purchase: the first seal is refused, nothing is doubled.
16. Collecting with 1,999,999,000 yang in the hand: takes what fits, the rest stays.
17. A sale in a private shop writes its line in `MarketSales`.
18. Property test: 10,000 random operations (list, withdraw, buy, end, collect, kill the process) on two processes, with the database
    refusing one unit in fifty. No item is lost or doubled across bag, storage and market; the yang of all, plus the boxes, plus the fees, is constant.

**Where not, and limits (ME4)**
19. Each line of the table: refused, with its text. 10 seconds after the last hit: allowed.
20. B is hit between hold and pay: nothing is bought and the listing is open again at once.
21. The 31st purchase of the day is refused and works again at 06:00. Level 19: refused.

**Search (ME5)**
22. 300 listings of one item: 100 results, lowest price per unit first (200 for 210,000 comes before 1 for 1,100), and the text that there are more.
23. With the packets of the original client: search, buy, and `Days` 1 lists three items. One forbidden item among them: none is listed. `Days` 0 opens a private shop.
24. 0xDA with a number that was not in the last result: refused.
25. A price of 1,000,000: the first request asks, the second within 20 seconds buys, one after 21 seconds asks again.
26. A listing that was sold is still in an old result: the request gets the text, and nothing moves.
27. 10,000 listings and 50 bots that search for 5 minutes: the tick p99 rises less than 5 %.
28. Byte tests of every packet that changes use.
