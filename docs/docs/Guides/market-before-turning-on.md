# Before you turn the market on

`Game:Market:Enabled` is false until you set it. Read this once first.

## What it needs

* **A sanctions service.** A purchase asks it whether the seller has a ban or a suspension in force, and a listing of such a seller is
  answered like a lost race ("gone"), so nobody can find out who is banned by trying. The game server takes `ISanctionService` from the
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
typed it. A hold stops the account from listing, buying and taking yang, and from being erased; it makes the balance row if there is none.
Give the permission to as few people as the work needs.

## What not to lower

* `PurchasesPerDay`, `MaxYangPerDay`, `PurchaseWaitSeconds`, `CollectWaitSeconds`, `AttemptWaitMilliseconds` (one attempt per player per
  second, counted in memory before any database call: a failing attempt still reads and waits for the write queue).
* `HoldSeconds` bounds: a short hold leaves no time to pay and seal.
* The listing floor: a listing cannot be below what the NPC shop pays for the item, or `MinPrice`, the higher.

## What it does not do

* A pause of the market (`Enabled` false) does **not** freeze a suspect: his balance can be taken again when it is on. Use the hold.
* Trades are free and unlimited by this system; a ring of many accounts multiplies the limits (they bound an account).
* The warnings (a price far from the usual, the same two accounts trading often) stop nothing: one line per pair and kind in an hour, in
  the log and on the screen of staff who are playing, with the account ids. A person looks.
