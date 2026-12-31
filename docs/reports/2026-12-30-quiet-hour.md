# Long ticks, the two wars and 30 dungeon copies

One hour on a quiet machine on 2026-12-30, after the measurement of the respawn ceiling (backlog S2-119, WM-8, KW-8, DG-21).

**In short**

- The long ticks of a running server (59 ms in the run that looked at them) are pauses of the garbage collector.
- Guild war (200 fighters, 100 watchers) and kingdom war (300 players): the p99 of a tick in the fight is under 2 ms, against the 20 ms of the [ROADMAP](../project/ROADMAP.md).
- 30 dungeon copies: a first number only. Test 28 of [dungeon pieces](../design/dungeons/dungeon-pieces.md) is **not** run as it is written.

Machine: AMD Ryzen AI 9 365 (10 cores / 20 threads), 31 GB of RAM visible, Windows 11; .NET SDK 11.0.101, Release, `GCNoAffinitize`. No build or test of anyone else ran. The server of `origin/main` at `1829a1e44`; server and bots on the same machine; tick rate 100 Hz; SQLite. The load test that ran the two wars had the throwaway line of the next section in it; the product code is that of `origin/main`.

**The collector these numbers are for.** The load test (the long ticks and both wars) runs the **server collector with DATAS**, the runtime's default: it sets `ServerGarbageCollection`, and no `DOTNET_GC*` variable changed it but `DOTNET_GCNoAffinitize=1`, which the projects set anyway. That is what `Executables/Single` runs. `Executables/Game` sets nothing and runs the **workstation collector, concurrent**, and so did the dungeon probe. The pauses below say nothing of how long they are in `Game` ([collector settings](../guide/guides/market-before-turning-on.md#the-garbage-collector-on-a-small-machine)).

## The long ticks

One run of the respawn ceiling at 10 (1,000 places, 42,000 monsters, 100 walking bots; the tool of branch `test/respawn-ceiling-load`, commit `d4825cdf9`), with a throwaway line in the load test for every tick over 20 ms: the collections, the pause of the collector, the time spent compiling and the lock contentions since the tick before. The line is not in the repository.

In the 120 s that were timed, two ticks were over 20 ms:

| Time in the window | Tick, ms | Collections gen0/1/2 | Pause of the collector, ms |
|---:|---:|---|---:|
| 6.1 s | 28.4 | 1/0/0 | 26.8 |
| 67.2 s | 59.1 | 1/1/0 | 57.6 |

Neither compiled anything, waited on a lock or used many processor cycles: the thread stood still for the collection. No fixed interval shows. The player save (every 30 s) does not line up with them. Which part of the tick was running was not measured: the server has no time for each part.

Before the window, while the places filled, ticks of 27 to 50 ms came once a second with no collection. That is the test itself, which kills the leaders on the tick once a second.

The wars below show the same: their ticks over 20 ms in a fight or at the gates each come with a collection. The longer ones in the first seconds of a server come with compiling. Why a gen1 collection takes almost 60 ms was not looked into.

## Guild war on its own map (WM-8)

`Pallasite.LoadTest guildwar --watchers 100 --fight-seconds 180`, one run: 200 fighters and 100 watchers, all on one spot.

| Step | Seconds | Tick p50 / p95 / p99 / max, ms | Sent MB/s | Allocated MB/s | CPU, % of a core | Pause of the collector, ms |
|---|---:|---|---:|---:|---:|---:|
| enter | 5.1 | 0.69 / 1.64 / 5.18 / 14.2 | 0.98 | 73.8 | 90 | 116 |
| meet | 4.4 | 0.20 / 1.13 / 1.58 / 4.3 | 2.20 | 6.4 | 26 | 0 |
| idle | 15.0 | 0.18 / 0.30 / 0.36 / 1.0 | 0.00 | 1.9 | 8 | 9 |
| fight | 180.0 | 0.40 / 1.11 / 1.43 / 28.7 | 2.75 | 9.9 | 70 | 384 |

No bot failed a step and the server logged no error. It refused 466 movements of the bots as too fast and put them back, so the fighters did not always stand where the tool meant them to. Allocation is that of the server process.

**What it decides:** the fight is far under 20 ms at p99. The page has no bound of its own. These figures replace the ones taken on a busy machine on its page as the ones to go by. Not measured on MySQL.

## Kingdom war with 300 players (KW-8)

`Pallasite.LoadTest war --bots 300`, one run: 100 places a kingdom, 500 monsters on each ground, 200 in round two.

| Step | Seconds | Tick p50 / p95 / p99 / max, ms | Sent MB/s | Allocated MB/s | CPU, % of a core | Pause of the collector, ms |
|---|---:|---|---:|---:|---:|---:|
| open | 3.0 | 0.19 / 0.44 / 0.79 / 11.7 | 0.26 | 4.4 | 37 | 0 |
| enter | 7.8 | 0.26 / 2.34 / 6.93 / 16.2 | 1.95 | 64.8 | 64 | 160 |
| idle | 15.0 | 0.18 / 0.34 / 0.44 / 0.6 | 0.00 | 0.3 | 6 | 0 |
| gates | 4.7 | 0.33 / 2.20 / 4.75 / 22.8 | 2.02 | 102.3 | 75 | 113 |
| fight | 60.0 | 0.48 / 1.21 / 1.56 / 18.7 | 3.86 | 12.6 | 83 | 191 |
| round2 | 30.0 | 0.45 / 1.15 / 1.69 / 17.9 | 2.44 | 15.2 | 61 | 67 |

No bot failed a step and the server logged no error; 104 movements were refused as too fast.

**What it decides:** on the tick, nothing stands against `Places` 100: the p99 is under 7 ms in every step. The bytes are 3.9 MB/s in all in the fight, about 13 KB/s for each player. The fight is Sword Spin only with a small hit, so it is the least a fight with every class costs (see [kingdom war](../design/combat/kingdom-war.md), section 3). Whether to raise `Places`, and to switch the war on, is not decided here: it was not tried with a real client.

## 30 dungeon copies (DG-21)

The nearest tool is the probe of `Game.Benchmarks`, which now takes the sizes: `dungeonprobe 3 60 30 8 260` and, as the baseline, `... 8 60`. 30 copies, 8 players each, three rounds of 6,000 ticks in one thread.

| Monsters in each copy | In all | Tick mean, ms | p99, ms (three rounds) | Longest, ms |
|---:|---:|---|---|---|
| 260 | 7,800 | 0.13 to 0.19 | 0.29 to 0.56 | 60 to 69 |
| 60 | 1,800 | 0.07 to 0.13 | 0.18 to 0.50 | 10 to 17 |

No error was logged and no copy was left; the managed heap came back to within 1.2 MB of where it began. In a second run at 260 the longest tick of each round was the second one, when all 30 copies get their monsters at once, and two ticks a round were over 20 ms.

**What it decides:** nothing yet; `MaxMonstersAtOnce` stays. The bar of test 28 is a p99 below 20 ms, and these are far under it, but the probe is not that test: the players stand and do not fight, there are no keys and no monsters that come back, there are no sockets, the monsters are put there in one step, and the allocation inside the tick was not measured. DG-21 stays open for the real test (DG-26 too: the seven floors were not measured).

## Each thing was run once

One run of each war and of the long ticks. They are not a comparison between builds.
