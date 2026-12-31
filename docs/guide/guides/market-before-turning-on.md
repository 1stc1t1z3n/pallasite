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

## Production checklist

Do these in order; each one is a thing that has gone wrong, or would, if left out.

1. **Sanctions service.** In the game host it is the typed client of the auth server: check that `Auth:BaseUrl` is the auth server's real address and
   that the credential is the one the auth server accepts. With the market on and no service registered the server refuses to start; with a wrong
   address it starts, and every purchase answers "try later" with a warning ("The sanctions service did not answer...") in the log.
2. **Settings** (`Game:Market:*`). Set `Enabled`, `MinLevel`, `MinPrice` and `MaxPrice` (shipped: 100 and 1,999,999,999; never above 4,294,967,295, since the packets carry 32 bits), the daily limits
   (`PurchasesPerDay`, `MaxYangPerDay`, `MaxListingsPerDay`), the waits (`AttemptWaitMilliseconds`, `PurchaseWaitSeconds`, `CollectWaitSeconds`,
   `SearchWaitSeconds`), `SanctionWaitSeconds` and `HoldSeconds` (10 to 300). A value outside what `GuardsAreValid` accepts stops the start with a message that names it.
   The shipped configuration keeps `Enabled` false, and a test checks that.
3. **The migration `AddMarketLimits`** (MySQL and PostgreSQL). The game host applies it at start (`MigrateAsync`), so make a backup of the database first and let one instance
   start before the others. To go back, from `src/Data/Game.Persistence`:
   `dotnet ef database update AddMarketSales --context MysqlGameDbContext --startup-project ../../Executables/Game -- --Database:Provider mysql --Database:ConnectionString "<connection>"`
   (the context is `PostgresqlGameDbContext` and the provider `postgresql` for PostgreSQL). Going back drops the staff's holds (see above) and keeps the balances.
4. **Who may use `/market_review`.** Give the permission to the group of the staff who watch the market, no more, and check that the command log shows who typed it.
5. **The shared cache (Valkey) is up.** Without it the server works with an in-memory floor: the search and hour counts, the rest after holds and the warnings
   are then per process and lost on a restart. Money limits do not depend on it (they come from `MarketSales`).
6. **What to watch in the logs.** Warnings: "The market has 20000 listings or more" (the search copy keeps the newest 20,000: the rest cannot be found), "The
   sanctions service did not answer..." (slow or down: purchases are refused), "The market copy could not be loaded", "A market listing of ... was not written",
   and the staff warnings `Market warning {Kind}`. A request that fails sends the player one "not possible now" reply and logs the cause.

## Opening in steps

1. There is no switch for staff only: `Game:Market` has `Enabled` and `MinLevel`. What one can do today is open it first on a test realm, or for a first day with a high `MinLevel` (so only the top characters can use it) and low daily limits (`PurchasesPerDay`, `MaxYangPerDay`, `MaxListingsPerDay`), and lower `MinLevel` and raise the limits when the first day looks right.
2. Watch `MarketSales` (prices against the usual ones, the same two accounts trading often), the holds that are left open, and the warnings above.
3. Look at the tick: in the benchmark `MarketTick`, compare the paced time of `Full` (20,000 listings, the searches, quotes and purchases the limits allow for 240 accounts) with `Off`, by the p99 of one tick: the market must add less than 5 % of the 10 ms of a tick. The numbers are printed at its setup, on lines that start `// market`.
4. Only then open it to everyone. If something looks wrong, hold the account (`/market_review <account> hold "reason"`) before turning the market off: a pause does not freeze a suspect.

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

Since PR 361 the programs of the solution do not tie the threads of the collector to the cores (`System.GC.NoAffinitize`; `DOTNET_GCNoAffinitize=0` ties them again).

Which collector a program runs with comes from its project, not from a setting of ours (only `NoAffinitize` is set, above):

* `Executables/Game` uses the plain SDK (`Microsoft.NET.Sdk`) and sets nothing, so it runs the runtime's default: **workstation, concurrent**.
* `Executables/Single` uses the web SDK (`Microsoft.NET.Sdk.Web`), which would turn the server collector on; its project sets `ServerGarbageCollection` to `false`, so it runs **workstation, concurrent** too ([measured](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/reports/2026-12-30-collector-settings.md)).

The measurements below were taken with `gcprobe`, which is a plain program with no setting of its own, so a row says "workstation" when no variable was given and "server" when it ran with
`DOTNET_gcServer=1`. The default rows describe what both programs run.
A realm chooses on its own machine with `DOTNET_gcServer=0` (workstation) or `DOTNET_gcServer=1` (server) in the environment of the process, or `System.GC.Server` in its runtimeconfig.

They were measured on a
machine of 4 cores and 6 GB for the process, MySQL, 20,000 listings, 240 accounts, 100 ticks a second for a minute, with `gcprobe market`
(`docs/guide/guides/benchmarks.md`). One run each on a shared machine: read the p99 as plus or minus 30 %, and the longest pause as a single event that varies a lot.

**A full evening** (5 searches, 2 quotes and 1 purchase a second, the workstation collector): tick p99 0.5 to 1.2 ms in five runs (the market off: 0.7 ms),
14 collections a minute, 1.7 MB allocated a second; the longest pause of a run was 3 to 60 ms. No promise is made that it stays under 10 ms: one
collection a minute can be long.

**The ceiling** (`Full`: 64 searches, 25 quotes, 25 opens and 12 purchases a second, far above any realm):

| Setting | Tick p99 | Longest pause | Pauses | Peak working set |
|---|---|---|---|---|
| default (workstation, concurrent) | 4.4 ms | 30 ms | 231, 1.2 s | 382 MB |
| workstation, not concurrent | 1.9 ms | 37 ms | 194, 0.7 s | 391 MB |
| server, DATAS on | 4.3 ms (p99.9 33 ms) | 26 ms | 34, 0.3 s | 481 MB |
| server, DATAS off | 1.8 ms | 15.6 ms | 10, 84 ms | 672 MB |

**Keep the default for every realm, the market included**, also on a machine of 4 cores and 8 GB that runs the database. The server rows above come from one run each at the market's ceiling, a load far above any realm.
The server collector with DATAS off and 2 heaps (`DOTNET_gcServer=1`, `DOTNET_GCDynamicAdaptationMode=0`, `DOTNET_GCHeapCount=2`, hexadecimal) has since been [measured](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/reports/2026-12-30-collector-settings.md), without the market,
two rounds, against the default:

| | Default | Server, DATAS off, 2 heaps |
|---|---|---|
| Ceiling world with a made-up 100 MB/s: longest pause of the run | 18 to 20 ms | 60 ms |
| Ceiling world: tick p99 | 2.3 to 2.8 ms | 1.8 to 1.9 ms |
| Ceiling world: peak working set | 441 to 451 MB | 865 to 866 MB |
| Guild war: longest pause of the run | 18 to 19 ms | 22 to 29 ms |
| Guild war: peak working set | 278 to 280 MB | 416 MB |

A realm with a very busy market runs `gcprobe market` on its own machine before switching. Without a busy market a world of players and monsters allocates almost nothing and the collector runs about once a minute. Do not raise the size of the youngest generation (`GCgen0size`) or the memory pressure setting: both were worse.
