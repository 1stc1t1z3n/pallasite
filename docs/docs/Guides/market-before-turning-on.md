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
