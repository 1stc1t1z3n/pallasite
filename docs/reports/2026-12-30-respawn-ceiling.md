# The respawn ceiling of groups without a leader: what it costs

With the classic respawn, a place keeps at most 10 of its largest groups without a leader (`RespawnOptions.LeaderlessCeiling`, PR 456 and 466). The measurement on a quiet machine was still owed (backlog S2-119), with a rule decided beforehand: if the p99 of a tick with walking players is over 5 ms, the ceiling goes from 10 to 5.

**In short: the ceiling stays at 10.** With 100 walking bots the p99 of a tick is 2.1 ms (median of three runs). At 5 it is 1.2 ms, also under 5 ms.

## Method

| | |
|---|---|
| Date | 2026-12-30 |
| Code | commit `d4825cdf9` (branch `test/respawn-ceiling-load`) |
| Machine | AMD Ryzen AI 9 365 (10 cores / 20 threads), 31 GB of RAM visible, Windows 11 |
| Build | .NET SDK 11.0.101, Release, `GCNoAffinitize` |
| Collector | Real server: **server, with DATAS** (the runtime's default; no `DOTNET_GC*` variable changed it but `DOTNET_GCNoAffinitize=1`, which the projects set anyway). Benchmark: **workstation, concurrent** |
| Load before the runs | about 8 % of the processor (desktop programs), no build, test or other server running |

The world is the one of the ceiling benchmark: a map of 6 x 6 units with 1,000 places, each a group of 4 (a leader and three). Only the leaders are killed, until no place fills any more. Then every place holds 42 monsters at ceiling 10 and 21 at ceiling 5.

- **Real server** (`Pallasite.LoadTest ceiling --ceiling 10|5`): 100 bots over the loopback stand on a grid over the ground and walk 1,000 units to and fro, 2 s each way. The tick is timed for 120 s (about 12,000 ticks of 10 ms). Three runs of each ceiling, in turns: 10, 5, 10, 5, 10, 5.
- **Benchmark** (`Game.Benchmarks ceiling 10000 1000 10|5`): the same ground in one thread, no sockets, 10,000 ticks one after the other. Two runs of each, in turns.

The load test sets `ServerGarbageCollection`, so its server collects as `Executables/Single` does. `Executables/Game` sets nothing and runs the workstation collector ([collector settings](../guide/guides/market-before-turning-on.md#the-garbage-collector-on-a-small-machine)): the pauses, the longest ticks and the memory below are not those of `Game`.

The ceiling of 5 was set with `Game:Respawn:MaxLeaderlessGroups`; the build is the same for both.

## Real server, 100 walking bots

Times of a tick in ms. Every run had all 100 bots in the game, walking and at their places at the end, and no error of the server or of a bot.

| Run | Ceiling | Monsters | p50 | p95 | **p99** | max |
|---|---:|---:|---:|---:|---:|---:|
| 1 | 10 | 42,000 | 1.168 | 1.785 | **2.098** | 58.9 |
| 2 | 10 | 42,000 | 1.116 | 1.769 | **2.088** | 61.7 |
| 3 | 10 | 42,000 | 1.203 | 1.931 | **2.312** | 64.5 |
| 1 | 5 | 21,000 | 0.667 | 1.083 | **1.285** | 1.9 |
| 2 | 5 | 21,000 | 0.651 | 1.032 | **1.204** | 52.8 |
| 3 | 5 | 21,000 | 0.652 | 1.040 | **1.220** | 1.9 |

The rest, over the same 120 s (range of the three runs):

| | Ceiling 10 | Ceiling 5 |
|---|---:|---:|
| p99 of the time between two ticks, ms | 11.1 to 11.4 | 10.8 |
| Times between two ticks over 50 ms | 1 to 2 | 1 |
| CPU of the server, % of one core | 26 to 30 | 21 to 22 |
| Allocation, MB/s | 1.02 to 1.03 | 0.89 to 0.90 |
| Allocation, bytes a tick | 10,648 to 10,815 | 9,317 to 9,413 |
| Collections gen0 / gen1 / gen2 | 2 / 1 / 0 | 1 / 1 / 0 |
| Pause of the collector, ms | 81 to 105 | 52 to 56 |
| Sent to one bot, bytes/s | 1,562 to 1,596 | 784 to 797 |
| Peak memory of the server, MB | 402 to 430 | 322 to 325 |

## Benchmark, one thread

Times of a tick in µs.

| Run | Ceiling | Players | mean | p50 | p99 | max |
|---|---:|---|---:|---:|---:|---:|
| 1 | 10 | 10, standing | 154 | 153 | 187 | 603 |
| 2 | 10 | 10, standing | 158 | 156 | 199 | 642 |
| 1 | 10 | 100, walking | 649 | 640 | 826 | 31,575 |
| 2 | 10 | 100, walking | 486 | 477 | 605 | 30,447 |
| 1 | 5 | 10, standing | 62 | 62 | 82 | 260 |
| 2 | 5 | 10, standing | 61 | 61 | 79 | 262 |
| 1 | 5 | 100, walking | 186 | 168 | 378 | 19,517 |
| 2 | 5 | 100, walking | 176 | 161 | 364 | 12,407 |

The benchmark also has two bounds of its own, which do not decide the ceiling. They compare the ground at its ceiling with as many monsters in whole places, with nobody walking:

| | Ceiling 10, run 1 | run 2 | Ceiling 5, run 1 | run 2 |
|---|---|---|---|---|
| Cost for each monster (bound +5 %) | +8.3 %, over | +10.2 %, over | +2.8 % | +7.1 %, over |
| Allocation for each step seen (bound +10 %) | within | within | within | within |

The bound on the cost for each monster is not met. In time it is small: 12 to 15 µs of a tick at ceiling 10, against the 5,000 µs of the rule. The cause was not looked for.

## What it decides

The p99 at ceiling 10 is 2.088, 2.098 and 2.312 ms, all on the same side of 5 ms. The median, 2.1 ms, is under the rule's limit by more than half, so the default does not change. The benchmark agrees: 0.6 to 0.8 ms with walking players.

## What these runs do not answer

- The server had no map attributes (no walls), and monsters and players moved at a stand-in run of 500 units a second, not at that of the client's animations.
- The bots walked and did not fight. The leaders were killed by the test, and not during the timed window.
- 42,000 monsters on one map is a worst case on purpose, but it is one map: not many maps, and not more than 100 players.
- The bots ran on the same machine as the server.
- Ceiling 10 is compared with ceiling 5 on one build, not with an earlier `main`.
- The longest ticks (53 to 64 ms in four of the six server runs, up to 32 ms in the benchmark) were not explained. They are too few to move the p99.
