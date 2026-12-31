# Player market

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Players sell and buy items from any map, without a shop and without the other player being in the game. This document has
the rules and the first five steps (ME1 to ME5). After ME5 there is a market that works with the original client on one
game process. Not built yet.

It stands on what exists: [private shops](private-shops.md), [storage](../items/storage.md), [stacks](../items/stacks.md),
[trades](trades.md), the [item history](../items/item-history.md) and the write queue ([ADR-003](../../decisions/ADR-003-write-behind.md)).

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
   everybody sees it at the same moment. A listing exists for everybody, the seller included, only **after its unit is committed**:
   the seller is told, and may withdraw it, only then, so a withdrawal never meets a row that is still in the write queue.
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
3. The yang is one number, **64-bit** (the sum of 4 % of up to twenty prices of 1,999,999,999 plus earlier balances passes
   the 32-bit range). A collection takes as much as the character may hold (below 2,000,000,000); the rest stays.
   It has the same two steps as a purchase (see *Collecting yang*).
4. **The yang of a sale never goes straight to the seller**, also when the seller is playing. The yang of a character is
   kept in the memory of one process and written whole; a write from another process would be lost or would overwrite it.
   The box is added to in the database, and only the seller's own session takes from it.
5. **Deleted and banned accounts.** There is no foreign key to the account. When an account is deleted, its open listings
   end and go to the box like any ended listing, and then the box and the balance are deleted with the rest of the account's
   data, in the account deletion flow (`p/account-deletion`), which also removes the account's rows of pending takes. The
   yang taken out of the game that way is counted as destroyed in the movement log. While a ban lasts the box is shut and
   listings go on ending normally; a lifted ban opens it again. The table `MarketSales` keeps both account ids as they were
   and is **for staff only**: no route of the site or of the management API that players use reads it.

### Collecting yang
Two steps, like buying, so that two characters of one account collecting at the same moment, also on two processes, never
make a unit fail:
1. **Take**, outside the tick, in a short transaction of its own: one conditional `UPDATE` (`Yang = Yang - x where Yang >= x`)
   and one row in a table of takes (an id, the account, the amount, the end of the take, 60 seconds). If the balance is
   smaller, the character gets a text and nothing else happens.
2. **Credit**, on the tick: it checks again that the amount fits under the yang limit and that the character is still allowed
   to act. If not, the take goes back to the balance. If yes, the yang is added in memory and one unit is queued that
   deletes the row of the take *if it is still there* and writes the character. This is the **seal**.
- A take that is not sealed (the process stopped, the player left) goes back to the balance by itself when its time ends: the
  job that ends listings adds the amount back and deletes the row in one transaction, so it happens once. Nothing is lost
  and nothing is doubled.
- The credit asks for the seal only if more than a third of the take is left, and queues it on the same tick, with no `await`
  in between.
- The unit of the seal is refused only if the take already went back, which the margin makes rare; it is handled as a
  known not-written, with a text, and **never ends the session** for the second of two characters that collect together.

### Buying
1. The buyer sends the number of the listing, and the price when the packet can carry it. A number that is not on sale, or a price that is
   not the one of that listing, is refused and nothing moves. One number has one price for ever, so **the price shown is
   the price paid**.
2. The item goes to the bag as it is, in a free slot (it is not stacked, as in a trade), or to the box without room.
3. The buyer pays exactly the price. Nobody buys from their own account.
4. **The payment refuses when too little of the hold is left** (less than a third of it) and is asked on the same tick as it
   is queued, with no `await` between the two, as the trades do. A slow database can then never let the hold end under a unit
   that already took the buyer's yang in memory.

### Fee
5 % in all, destroyed: **1 % when listing** and **4 % when it sells**, each rounded up. The seller sees both before
confirming. These are the default values, and they are settings.

The study in [game-loop-and-balance.md](../characters/game-loop-and-balance.md) asks for 3 % on shops. This is 5 because selling from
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
| holds open at the same time | 3 per account |
| holds without a purchase | 5 in an hour per account, then 10 minutes without buying |
| searches per account | 1 every 2 s, 20 a minute, 300 an hour |
| yang moved in the market per account and day, bought plus sold | 4,000,000,000 (our choice, see below) |

"Newest first" is not an order of the search: it would serve almost only programs. The day changes at 06:00 Lisbon time,
like the quests.

**Where the counters live.** Purchases per day and the yang moved per day are **counted from `MarketSales`** (an index on
account and time), so a lost cache cannot reset what guards money. The shared cache is only a fast path in front of that count.
The counters of the searches and of the holds may live in the cache alone: they guard time, not money. Everything that is
counted per account counts all the characters of the account together.

**Yang moved per day (`MaxYangPerDay`, a setting).** It is the sum of what the account bought and sold in the day, so it limits
money going out and coming in. The default of 4,000,000,000 is our choice, not a figure from the study: it is about twice the
highest single price, and the economy model (about 60 million yang a day left over for 200 players) has no normal account
near it. We will look at the real distribution after the first weeks and move it.

**Usual price.** In ME4 the server keeps a usual price for each item (the median of the last sales in `MarketSales`) and
writes a line to the staff log, with an alert for the game masters, when a listing is far from it (a factor of 20 or more
either way, with at least 10 sales behind the usual price). It takes no action by itself: a human looks.

**Sellers under a sanction and balances under review (ME4).** A listing whose seller has a ban or a suspension in force is not for sale:
a buyer is told the item is gone, and the hold is let go; the listing is still the seller's, and it ends or is withdrawn as usual
once the sanction ends. A game master can hold the balance of one account with `/market_review <account> hold` (and `release`): while
it is held nothing can be taken from it and the account cannot be erased (the erasure answers "staff" and changes nothing). The
command has a permission, so the command log of the staff has a line for it with who ran it and on whom; `/market_review <account>`
without a word shows the balance and the five accounts that traded most with this one since 06:00 (count and yang), read from
`MarketSales`: that is the reading of pairs for the staff. Collecting is paced too: one collection every 2 s per player, because each
one waits for the write queue.

**Decisions of the review of ME4.**
- The listing floor is what the NPC shop pays for the item (`Shop.SellPrice`) or `MinPrice`, the higher: the NPC's price and nothing more, not a protection
  against passing value. A listing far below the usual price (10 sales) warns the staff at the listing; it is not held or refused. Trades are free anyway.
- The hold of a balance also stops the box and withdrawing (they wait, nothing is lost); the player reads the text of a closed market; it keeps who, when and why
  (`HeldBy`, `HeldAt`, `HeldReason` on `MarketBalance`, in `AddMarketLimits`); `release` shows them and the log says who let it go.
- The sanctions call may fail: the hold is let go and the buyer is told to try later. The warnings go to the staff who may use `/market_review`, on the tick.
- Looking at the box and the sales is not paced; acting is.
- The warnings carry the account ids, at most one for the same pair and kind in an hour, and go to the staff who are playing as well as to the log.
  We do not hold sales for review.
- A seller under a sanction gets the answer of a plain lost race ("gone") and his listings are hidden from the search (ME5).
- `ISanctionService` is taken from the scope of the purchase (it is scoped in `Single`, and a typed client in the game's own host); the market
  does not start with it on when the service cannot be had.
- Every attempt (listing, withdrawing, buying, collecting) is paced in memory before any database call: `AttemptWaitMilliseconds`.
- The open holds count in the yang of the day (a hold to withdraw counts too: the safe side).
- `/market_review <account> [days]` (7 by default, 30 at most, ten accounts, both ways); `hold` and `release` need a reason that stays in the command log; a hold
  makes the balance row when there is none and stops listing and buying as well as taking.
- Known and left: a ring of many accounts multiplies the limits (they bound an account); the day is fixed at 06:00; `ItemMovements` is kept
  longer than `MarketSales`. See `docs/guide/guides/market-before-turning-on.md`.

**Where the refusals are (ME4).** The question "may this player use the market now" is `MarketService.WhyNot`. The actions that move yang
elsewhere are refused while a yang unit of the market is in flight (one round trip): `Shop.BuyAsync`, `Shop.SellAsync`,
`ItemRefinement.Check`, the sash combine, `GuildFounding.CheckAsync`, `PlayerEntity.DropGoldAsync`, `GrantAsync`, `OpenBoxAsync` and
`CanKeepTrade` (trades and private shops). A conflict on the market hold keeps the session (`StorageConflictException.Market`); a conflict
on a row of the player's own bag or storage ends it.

The confirmation after 20 seconds for a price of 1,000,000 or more is only a guard against a wrong click, nothing more.

**Open holds in the limits.** A hold that is open counts as a purchase in the daily limits and in the yang moved per day until
it ends, so holds cannot be used to start many purchases that have not been counted yet. The sums of yang are read and added as
64-bit numbers.

**Refused attempts count too.** The daily counters (purchases, holds) count the attempts that took a hold, also when the purchase was then
refused or abandoned: a hold that did not end in a purchase is still one of the day. Only the listings of the day count what was written.
Known ceiling: two characters of one account listing at the same moment can both pass the check, so a day may end one over its limit.

**Repeated sales between two accounts.** In ME4 a warning goes to the staff when the same two accounts trade with each other
more than a set number of times in a day (default 5), whatever the prices are: the usual-price warning needs ten sales to know
what is usual, and this one needs none. It is a warning only, and nothing is stopped.

**How long `MarketSales` is kept.** The table is kept for 400 days (setting `SalesKeptDays`) and then rows are deleted in small
batches by the same job that ends listings. When an account is erased, its sales stay for that time with the account ids as they
are (a number only, no name), because the table is the one source of prices and of the staff checks; after the time they go.
The sales table is read by no route that a player can reach, and a test goes through the routes of the management API and the
site and checks that none of them returns it.

---

## Two buyers at the same moment

They can be on two processes, so the database decides. A purchase has three parts:

1. **Hold**, outside the tick, in a short transaction of its own, not through the write queue: one conditional `UPDATE`
   that sets the hold for this purchase (a `Guid`) for 60 seconds, only if the listing is open. One row changed: this
   buyer has it. No row: somebody was faster, the player gets a text and nothing else happens. An account may have only
   a few holds open at once (see the limits), counted per account.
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
  and the unit is refused with the conflict that **keeps the session**, as the storage does (`StorageConflictException`): the
  buyer gets a text, the yang and the item in memory go back as they were, and nothing is doubled. A lost hold never ends a
  session; only a write whose outcome is unknown does.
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

`MarketBalances`: account id, yang (a 64-bit number). Changed only by adding and taking (`+x`, `-x where the balance is enough`),
never written whole.

`MarketTakes`: id, account id, yang, end. One row for each take that was made and not yet sealed (see *Collecting yang*).

`MarketSales`: when, vnum, count, price, fees, seller and buyer accounts, market or private shop. One row per sale, written in
the unit of the sale. **Private shops write here too**, so that prices and statistics have one source. Indexed by account
and time (both accounts). It is for staff only.

No foreign keys to the account, which lives in the auth database, as in the storage. The new tables need migrations for the
three providers.

**Clock.** The clock of the database is used for holds and ends, so that two processes agree. The time in which the server is
stopped counts.

**Item history.** New reasons, with the next free numbers when each step is merged: listed, withdrawn or came back, bought
on the market, collected (yang), listing fee. An item goes from the player to nobody and from nobody to the player, as in the
storage. The rows in the box write their line when they are collected.

**Settings** (`Game:Market`): `Enabled` (false until ME4), `MinLevel` 20, `MaxListings` 20, `MaxListingsPerDay` 40, `MaxTogether` 40,
`AllowedHours` [24, 72], `HiddenSeconds` 60, `ListingFeePercent` 1, `SaleFeePercent` 4, `HoldSeconds` 60, `PurchasesPerDay` 30,
`FightSeconds` 10, `MaxYangPerDay` 4,000,000,000, `MaxHoldsOpen` 3, and the limits of the search. The counters that guard money are
counted from `MarketSales`; the cache is only faster. The counters of the searches and of the holds may start again if the
cache is lost.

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
- Every flow uses `BeginCommitUnit`: database first, then memory and client. A listing is shown and can be withdrawn only
  after its unit is committed.
- The balance is a 64-bit number.
- Nobody can buy yet.

### ME3 - Buying (M)
Depends on ME2.
- Hold, pay, seal. The balance of the seller, the sale fee, `MarketSales` (also from private shops), collecting yang.
- The metric `YangDestroyed` with `shop_tax`.
- `/market_buy <number> <price>`, for the tests and until ME5.
- Texts for the seller: at once if the seller is on this process, and a summary on login.
- Collecting yang in two steps (take, credit, seal) and the table of takes, with the job that gives back a take that was
  not sealed. The pay step refuses when less than a third of the hold is left.
- The account deletion and the ban, as written in *The box*; the deletion is agreed with `p/account-deletion`, and one of the
  two branches tests it.

### ME4 - Where not, and the limits (S)
Depends on ME3.
- One question, "may this player use the market now, and if not, why", with the table above. It starts from `CanStartTrade` and
  adds the fight, the duel and the market's own action in progress. It is asked when the request arrives **and again on the tick
  after the hold**.
- Level, purchases and listings per day, waits, holds open and holds without a purchase, searches per account; all counted per
  account, and the money ones from `MarketSales`.
- `MaxYangPerDay`, the usual price and the alert to the staff for prices far from it.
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
News between processes through the shared cache; private shops in the same search, with their place; packets with more fields for clients that support them; pages for the staff
and for a website. Auctions, buy orders and buying part of a stack are not planned.

---

## What the market window needs from the server

The original client has no packets for a market window, so the window is ours and uses **packets of our own in `Pallasite.Protocol`**
(new opcodes in a range the original client never sends; a client without the window ignores them, and no packet of the
original client changes). Design only, nothing is built:

1. **One reply for every command.** Each request carries a number chosen by the client, and the server answers it with one
   `MarketReply { request, code, ... }`, refusals included. `code` is a number the window recognises (ok, closed, level, fight, duel,
   window open, busy, too fast, day limit, yang limit, not on sale, price changed, no yang, too late, box full, ...), with the same
   texts as chat for old clients. The chat line stays for the original client and for the logs.
2. **While the server answers.** The window shows "waiting" until the reply with its request number arrives, and shows it again
   as busy if no reply comes within a time set by the client (the server replies to every request, a hold included, so the
   wait has an end).
3. **Before a purchase.** `MarketQuote { number }` answers, from the database and without a hold, with the price, whether the item
   would go to the bag or to the box (room in the bag, and the 40 things), the fee, and whether the listing is still open. The window asks
   it when an entry is selected; the hold still decides.
4. **The usual price.** Each listing in the search result carries the usual price per unit of its item (from ME4, 0 when fewer than 10
   sales), and the seller's window shows it before the price is typed. The window may warn above ten times; the server
   warns the staff at the factor of the setting.
5. **Counts and limits.** `MarketStatus` is sent when the window opens and after every change: listings, things (listings plus box,
   the "9/40"), the limits (20, 40, purchases and yang left today, the wait between purchases) and the yang waiting in the box.
6. **Search and pages.** `MarketSearch { request, filters, page }` (the filters are class, item type, item subtype, level, price and the beginning of the name; a subtype without its type is a bad request) is answered by `MarketPage { request, page, pages, entries }` of at most
   25 entries; each entry is the number of the listing, the item, the count, the price, the price per unit, the usual price, the name of
   the seller and the time left. Pages are cut from the same immutable copy of ME5, ordered by price per unit, and an old page is
   only a list of numbers: the hold decides.
7. **Own listings and box** are `MarketOwn { request }` and the box likewise, in the same page form; collecting, withdrawing and
   buying are `MarketAct { request, kind, number, price }`.
8. **Limits of the packets.** Each opcode has its place in the packet limits (one search every 2 seconds, as in the table), is refused before
   login phase, and every field is checked as for any packet (price and number in range, strings short).
9. **Compatibility.** The headers 0xE0 to 0xEF are not used by the original client in either direction.  The commands of the chat (`/market_*`) stay and answer in chat; the original client is untouched.
10. **Byte tests.** Every new packet has a serialization test, as the rules ask, even without a C++ struct to compare with: the
    layout is written in the document of the protocol.

**The player's own sales.** A route `MarketOwnSales { request }` may show the asker's sales of the last days (when, item, price, fee, and
whether bought or sold; never the other account, only the name of the item and the price). It reads only the rows where the asker's account is
the seller or the buyer, selected in the query by the account of the connection (never by a number the client sent), at most 50 rows
and 14 days. This keeps the rule: the table is still read by no route that a player chooses the rows of, and what leaves is a
projection of the asker's own rows without the other account id. The test that no player route reads the table is changed to
allow this one named query and nothing else.

---

## Texts

In `Texts`, in both languages.

| Id | Portuguese | English |
|---|---|---|
| `market.listed` | {0} à venda por {1} yang durante {2} h (taxa {3}, recebes {4} yang). Retirar é grátis no 1.º minuto. | {0} on sale for {1} yang for {2} h (fee {3}, you get {4} yang). Free to withdraw in the first minute. |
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
| `market.purse-full` | Não podes levar mais yang contigo. Os teus {0} yang ficam à espera na Caixa do Mercado. | You cannot carry more yang. Your {0} yang stay waiting in the Market Box. |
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
    A listing is not seen, and cannot be withdrawn, before its unit is committed.
    No route that a player can reach returns `MarketSales`.
    A deleted account: its listings end into the box, and the box, the balance and the takes are deleted with the account. A banned one cannot collect until the ban ends.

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
16. Collecting with 1,999,999,000 yang in the hand: takes what fits, the rest stays. With 1,999,999,999: a text (and the code 125, `PurseFull`)
    says that the purse is full and how much waits; the items of the box are still collected.
    Two characters of one account collect at the same moment, on two processes: the yang is paid once and no session ends.
    A take that is never sealed goes back to the balance when its time ends, once.
    A pay step with less than a third of the hold left is refused, and the hold goes back.
17. A sale in a private shop writes its line in `MarketSales`.
18. Property test: 10,000 random operations (list, withdraw, buy, end, collect, kill the process) on two processes, with the database
    refusing one unit in fifty. No item is lost or doubled across bag, storage and market; the yang of all, plus the boxes, plus the fees, is constant.

**Where not, and limits (ME4)**
19. Each line of the table: refused, with its text. 10 seconds after the last hit: allowed.
20. B is hit between hold and pay: nothing is bought and the listing is open again at once.
21. The 31st purchase of the day is refused and works again at 06:00. Level 19: refused.
    With the cache emptied in the middle of the day, the limits of purchases and of yang moved still hold, because they are counted from `MarketSales`.
    More than `MaxYangPerDay` bought and sold by one account, with two characters: refused. A listing far from the usual price writes the alert for the staff and is not stopped.
    A fourth open hold of one account, from a second character: refused.

**Search (ME5)**
22. 300 listings of one item: 100 results, lowest price per unit first (200 for 210,000 comes before 1 for 1,100), and the text that there are more.
23. With the packets of the original client: search, buy, and `Days` 1 lists three items. One forbidden item among them: none is listed. `Days` 0 opens a private shop.
24. 0xDA with a number that was not in the last result: refused.
25. A price of 1,000,000: the first request asks, the second within 20 seconds buys, one after 21 seconds asks again.
26. A listing that was sold is still in an old result: the request gets the text, and nothing moves.
27. 10,000 listings and 50 bots that search for 5 minutes: the tick p99 rises less than 5 %.
28. Byte tests of every packet that changes use.

## Decisions of the private reading of ME5

- **Kingdoms:** one market for all kingdoms (one channel, few players at the start; the owner may change it). The seller's name is shown only to
  the seller's own kingdom; the others read the name of the kingdom (`Shinsoo`, `Chunjo`, `Jinno`). The own lists show the own name. The kingdom
  is read with the copy of the search, not stored in the listing.
- **A banned seller cannot be told apart.** Search, quote and buy use the same answers of the sanctions service, kept 45 seconds (the buy asks
  again, it moves money). The quote of such a listing says "not on sale"; the buy says what a lost race says (`TooLate`).
- **What a refusal costs:** the status (about six reads) follows a success only. Open, quote and own lists share one pace in memory (a third of
  `AttemptWaitMilliseconds`). The headers 0xE0 to 0xE4 have limits in `PacketLimitOptions` (5, 5, 3, 3, 2 a second).
- **The search runs on the tick:** the copy keeps the folded names, the kind, the level, the jobs, the unit price and the usual price of each item;
  it holds at most 20,000 listings (the oldest numbers); the sellers' sanctions are kept 45 seconds.
- **Search limits** have a floor in memory per account (the wait and the minute), always; the shared cache adds the hour and the other processes.
- **The reply code** of a request is kept in a box of its own for the request (`AsyncLocal`), so a second packet cannot change the first one's answer.
- **A shipped configuration never has the market on** (a test).
- **Counted as not valid:** number 0, an unknown kind of act, and a subtype without a type. A number above the ones in use is only a listing that is not there.
- **The copy** is rebuilt at most once in 10 seconds, in the background; the older copy is served meanwhile and only the first load is waited for. The usual prices of the copy come from one query (the last 30 days). A seller reads his own new listing at once: his lists come from the database, not from the copy.
- **A place for a search** is taken before the account's search count, so a busy server never costs a search. The sanctions are asked by one search at each expiry; the others wait for that answer.
- **A quote** does the same work for a banned seller as for any other.
