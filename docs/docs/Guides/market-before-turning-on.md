# Before you turn the market on

`Game:Market:Enabled` is false until you set it. **Keep it off until the window and the search of ME5 are in `main`**: without them the market has no client side. Read this once first.

## What it needs

* **A sanctions service.** A purchase asks it whether the seller has a ban or a suspension in force, and a listing of such a seller is
  answered like a lost race ("gone"), so nobody can find out who is banned by trying. When the service fails or does not answer within
  `SanctionWaitSeconds` (5), the purchase is refused with "not possible now, try later", the hold is let go and an error is logged. The game server takes `ISanctionService` from the
  scope of each purchase, and **refuses to start** with the market on when none is registered. In `Single` it is the auth server's own;
  in the game's own host it is the typed client that calls the auth server (same credential as the rest).
* **The migration `AddMarketLimits`** applied before the new code runs: the erasure of an account reads the balance's `Frozen` column on
  every erasure, market on or off.
* **The shared cache** (Valkey) in production: the counters of searches, the rest after holds without a purchase and the warnings live
  there. They guard time, not money; the money limits are counted from `MarketSales` and survive a lost cache.

## Who may use the review

`/market_review <account> [days]` shows the balance, whether the staff holds it, and the ten accounts it traded most with in the last
days (default 7, up to 30), in both directions. `/market_review <account> hold "reason"` and `release "reason"` hold and release it. The
command needs a permission group like every staff command, the reason is required, and the line is kept in the command log with who
typed it. A hold stops the account from listing, buying, withdrawing and collecting (items and yang), and from being erased; nothing is lost, it all waits.
The player reads only "the market is closed for a moment", the same as for a closed market. The hold keeps who put it, when and why; `release`
shows them and writes who let it go in the log (no higher rank is needed for it). It makes the balance row if there is none.
The warnings go only to players who may use `/market_review`.
Give the permission to as few people as the work needs.

Going back down through the migration drops the staff's holds with their columns (`Frozen`, `HeldBy`, `HeldAt`, `HeldReason`); the balances stay. `HeldBy` is the
account number of the staff member, not a name: an erased staff account leaves its number in the balance it held, and nothing else.

## What not to lower

* `PurchasesPerDay`, `MaxYangPerDay`, `PurchaseWaitSeconds`, `CollectWaitSeconds`, `AttemptWaitMilliseconds` (one attempt per player per
  second, counted in memory before any database call: a failing attempt still reads and waits for the write queue).
* `HoldSeconds` bounds: a short hold leaves no time to pay and seal.
* The listing floor is the NPC shop's price (or `MinPrice`, the higher) and nothing more: it is **not** a protection against passing value between
  accounts, since a price just above it still moves almost everything. What looks for that is the warning below.

## What it does not do

* A pause of the market (`Enabled` false) does **not** freeze a suspect: his balance can be taken again when it is on. Use the hold.
* Trades are free and unlimited by this system; a ring of many accounts multiplies the limits (they bound an account).
* The true limits: a price far *below* the usual one (10 sales or more) warns the staff when it is listed, and is neither held nor refused, because
  honest bargains exist; a price far above or below warns again at the purchase.
* The warnings (a price far from the usual, the same two accounts trading often) stop nothing: one line per pair and kind in an hour, in
  the log and on the screen of staff who are playing, with the account ids. A person looks.

## The garbage collector on a small machine

The server ships with the runtime's defaults (workstation, concurrent) and nothing sets them for you; the realm chooses on its own machine. With the
market busy, the collector is what shows in the tick (the database calls are off it). Measured on a machine of 4 cores and 6 GB for the process,
the whole market busy (20,000 listings, 240 accounts, MySQL) at 100 ticks a second for a minute, one run each, so read the p99 as plus or minus 30 %:

| Setting | Tick p99 | Longest pause | Pauses | Peak working set |
|---|---|---|---|---|
| default (workstation, concurrent) | 4.4 ms | 30 ms | 231, 1.2 s | 382 MB |
| workstation, not concurrent | 1.9 ms | 37 ms | 194, 0.7 s | 391 MB |
| server, DATAS on | 4.3 ms (p99.9 33 ms) | 26 ms | 34, 0.3 s | 481 MB |
| server, DATAS off | 1.8 ms | 15.6 ms | 10, 84 ms | 672 MB |

For a machine of 4 cores and 8 GB that also runs the database: `DOTNET_gcServer=1`, `DOTNET_GCDynamicAdaptationMode=0` (DATAS off) and
`DOTNET_GCHeapCount=2` (hexadecimal; two heaps leave cores to the database; the table above ran with one heap per core, 4, so this value is a recommendation that was not measured). It costs memory (the process holds more) and gains a tick that does not
stall on the collector. Without a busy market the choice makes no difference: a world of players and monsters allocates almost nothing and the collector
runs once a minute. Do not raise the size of the youngest generation (`GCgen0size`) or the memory pressure setting: both were worse.

The usual price of an item in the search is up to 5 minutes old (the copy is read light between whole rereads); a purchase asks the database.
