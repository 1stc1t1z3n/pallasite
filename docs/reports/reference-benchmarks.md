# Benchmarks: reference results

Reference for rule 5 of `CLAUDE.md`: the benchmarks must not regress by more than 5 %. Always compare on the same machine and with the same job. Between different machines, only the ratios count.

## Run

| | |
|---|---|
| Date | 2026-12-20 |
| Code | commit `e1560789` (branch `perf/S1-82-alocacoes-tick`), on top of `main` `b23ea80e` (S1-82: the benchmark's server and connections stop being NSubstitute substitutes) |
| Machine | AMD Ryzen AI 9 365 (10 cores / 20 threads), 32 GB of RAM (31 GB visible), Windows 11 |
| Runtime | .NET SDK 11.0.101, .NET 11.0.1 X64 RyuJIT x86-64-v4 |
| BenchmarkDotNet | 0.15.8, `Job=ShortRun` (3 warmup iterations + 3 measured), `InProcessEmitToolchain` |

To run, from `src/`:

```bash
dotnet run --project Tests/Game.Benchmarks -c Release -- --job short --filter "*"
```

`ShortRun` gives wide error margins (see the `Error` column). To compare two builds against the 5 % rule use the benchmark on demand ([guide](../guide/guides/benchmarks.md)): on a machine in use a run before and one after say little.

## What each benchmark covers

- `WorldUpdateBenchmark.World_Tick`: one tick of `World.Update`, which calls `Map.Update` (spawns, mob AI and movement, entity updates). With players among the mobs, it also covers the broadcast of movements to nearby connections. The world comes from `Tests/Shared/TickWorld.cs`, shared with the guard test. The server and the connections are hand-written fakes (`FakeServer`, `FakeConnection`) that do not allocate: the connection discards the packet, so there is no socket or serialization.
- `FarMonstersBenchmark.FarMonsters_Tick` (S2-02): one 10 ms tick (100 Hz) with 10 players together and the monsters spread over the map, almost all with nobody near. 4000 is the fullest real map; 70 000 is a process with all the maps; 0 is the cost of the players.
- `PlayerMoveBenchmark.Player_Move`: one player walking among 10 or 50 others. It measures the `CharacterMoveHandler` (validation and broadcast to all players in view) and the tick after it (`Map.Update` sees again who is in view of the player that moved).
- `EventSystemBenchmark.Events_Tick` (S1-148): one tick of the timed events (pings, affects, items on the ground, respawns) with 1000 or 20 000 pending, none or 1 % due per tick.
- `PacketSerializationBenchmark`: serialization of `CharacterMoveOut` (cost per packet of the broadcast) and of `ShopOpen` (the biggest packet: 40 items with 7 bonuses each), and deserialization of `CharacterMove` from a stream (the read path).

## Results

### PacketSerializationBenchmark

| Method                                   | Mean         | Error         | StdDev     | Gen0   | Allocated |
|----------------------------------------- |-------------:|--------------:|-----------:|-------:|----------:|
| Serialize_CharacterMoveOut               |     7.344 ns |     18.260 ns |   1.001 ns |      - |         - |
| Serialize_ShopOpen                       | 9,958.465 ns | 17,582.143 ns | 963.737 ns |      - |         - |
| Deserialize_CharacterMoveFromStreamAsync |   335.807 ns |    311.050 ns |  17.050 ns | 0.0038 |      32 B |

### WorldUpdateBenchmark

| Method     | _mobAmount | _playerAmount | Mean         | Error        | StdDev       | Allocated |
|----------- |----------- |-------------- |-------------:|-------------:|-------------:|----------:|
| World_Tick | 0          | 0             |     73.56 ns |     78.52 ns |     4.304 ns |         - |
| World_Tick | 0          | 1             |     81.59 ns |     59.85 ns |     3.280 ns |       1 B |
| World_Tick | 0          | 10            |    230.83 ns |    539.31 ns |    29.561 ns |       1 B |
| World_Tick | 100        | 0             |  2,074.37 ns |  6,159.44 ns |   337.620 ns |         - |
| World_Tick | 100        | 1             |  1,258.46 ns |  1,231.75 ns |    67.517 ns |       1 B |
| World_Tick | 100        | 10            |  1,525.83 ns |  1,900.82 ns |   104.190 ns |       1 B |
| World_Tick | 1000       | 0             | 11,208.39 ns | 10,008.59 ns |   548.605 ns |       1 B |
| World_Tick | 1000       | 1             | 18,221.52 ns | 61,729.79 ns | 3,383.618 ns |       1 B |
| World_Tick | 1000       | 10            | 13,567.67 ns | 38,283.59 ns | 2,098.453 ns |       1 B |

### PlayerMoveBenchmark

Separate run, on branch `perf/nearby-sem-boxing` (2026-12-20, same machine, `--job short`). The times have the wide `Error` of `ShortRun`.

| Method      | _playerAmount | Mean     | Error    | StdDev   | Gen0   | Allocated |
|------------ |-------------- |---------:|---------:|---------:|-------:|----------:|
| Player_Move | 10            | 516.6 ns | 821.6 ns | 45.03 ns | 0.0048 |      40 B |
| Player_Move | 50            | 4,238 ns | 2,562 ns | 140.4 ns |      - |      40 B |

### FarMonstersBenchmark

Before and after idle monsters sleep between steps (branch `perf/monstros-perto`, 2026-12-21, same machine, `--job medium --iterationTime 250`, two runs of each, interleaved).

| _mobAmount | Before | After | Allocated before | Allocated after |
|----------- |------:|-------:|--------------:|---------------:|
| 0          | 180 / 183 ns | 184 / 182 ns | - | - |
| 4000       | 53,4 / 42,9 µs | 24,4 / 25,5 µs | 102 B | 2 B |
| 70000      | 2,45 / 2,67 ms | 1,26 / 1,16 ms | 1839 B | 66 B |

Before and after the tick visits only what is awake (`perf/idle-world`, 2026-12-26, this machine with other work on it, processor cycles from `probe`, 10 runs of each in turns; median):
4000 monsters 118,000 -> 84,700 cycles (pairs -36.7 %, from -50 to +3).

### IdleWorldBenchmark

30 maps with 4000 monsters each, and 0 or 10 players on one of them (`perf/idle-world`, 2026-12-26, as above). One tick of 10 ms, in cycles.

| _players | Before | After |
|--------- |-------:|------:|
| 0  | 6,578,704 | 1,631 |
| 10 | 9,002,584 | 127,014 |

### EventSystemBenchmark

S1-148 (branch `perf/regen-e-ritmo`, 2026-12-21, same machine, `--job short`, one run with the machine loaded at ~55 % CPU: indicative). One tick of `EventSystem.Update` with N pending events; `_duePercent` 1: one in every hundred runs on each tick (each one every second at 100 Hz).

| _events | _duePercent | Mean | Allocated |
|-------- |------------ |-----:|----------:|
| 1000 | 0 | 1,42 µs | - |
| 1000 | 1 | 1,95 µs | - |
| 20000 | 0 | 33,8 µs | - |
| 20000 | 1 | 39,9 µs | - |

The cost is that of visiting every event on each tick (~1,7 ns each); the ones that run add little. 20 000 is the worst case of every monster group on every map dead at the same time.

With a queue by time (`perf/idle-world`, 2026-12-26, cycles from `probe` as above) the events that wait cost nothing and the ones that run cost more, an exit and an entry of the queue each:

| _events | _duePercent | Before | After |
|-------- |------------ |-------:|------:|
| 1000 | 0 | 5,321 | 320 |
| 1000 | 1 | 6,050 | 4,187 |
| 20000 | 0 | 114,596 | 59 |
| 20000 | 1 | 134,835 | 141,414 |

### GameEventsBenchmark and KillBenchmark

ADR-008 (branch `feat/features`, 2026-12-22, same machine, .NET SDK 11.0.101, `--job short --iterationTime 250 --iterationCount 12`). One event of the features, with listeners that do almost nothing:

| Listeners | Fact | Modifier | Allocated |
|--: |--:|--:|--:|
| 0 | 3.7 ns | 3.2 ns | - |
| 1 | 62 ns | 63 ns | - |
| 5 | 181 ns | 168 ns | - |

Almost all of it is the clock, read once more than there are listeners.

A hit raises no event, and a kill by one player raises three: about 10 ns, 0.15 % of a kill. `KillBenchmark` cannot show so little, and what it shows is not settled. All with nobody listening, tiered compilation off, and other work on the machine:

| Comparison | Change (median of the pairs) | 95 % interval |
|---|--:|--:|
| `main` to the branch, 60 alternated pairs | +5.7 % | -0.4 % to +14.4 % |
| `main` to the branch, 42 rounds, process on two threads at high priority | +3.2 % | -5.9 % to +14.6 % |
| `main` to **a copy of itself**, the same 42 rounds | -4.1 % | -10.8 % to +2.5 % |

Two copies of the same code differ as much as the two versions, so this neither shows a loss nor rules out one under 5 %. The allocation is the same (1.74 to 1.77 KB). Repeat it on a machine with nothing else running before reading more into it.

### CrowdBenchmark: a crowd in one view

240 players and 1,800 monsters at one spot (a guild war, a boss, the town), 960 of the monsters fighting. `Crowd_Tick`: a tick of 10 ms with 6 hits and 5 moves;
`Crowd_Move`: one move and the tick after it. Before and after the view in O(n) (`perf/view-in-a-crowd`, 2026-12-23, this machine with other work on it, the benchmark
on demand with 5 rounds: the direction, not a judgement of 5 %). The CPU time of one call, the median:

| Case | Before | After | Change [95 % interval] |
|---|--:|--:|--:|
| `Crowd.Crowd_Tick` | 57.9 ms | 4.2 ms | -92.8 % [-96.6, -77.8] |
| `Crowd.Crowd_Move` | 13.9 ms | 1.2 ms | -91.3 % [-93.6, -89.3] |
| `WalkAmongMonsters.Walk(portals=0)` | 134 µs | 39 µs | -70.7 % |
| `PlayerMove.Player_Move(playerAmount=50)` | 28.4 µs | 17.5 µs | -38.4 % [-50.8, +0.7] |
| `WorldUpdate.World_Tick(mobAmount=1000,playerAmount=10)` | 19.0 µs | 19.3 µs | +1.6 % [-15.2, +32.6] |

- Before, each entity in the view of the one who moved was looked up in a list of what the quad tree found: O(n²), 2,040 × 2,040 for one move.
- What is left of a move in the crowd (about 1 ms) is the query of the quad tree over 2,040 entities and the work for each one in view; to be measured on a runner.
- Both cases are among the default cases of the benchmark on demand.

`Crowd_AllWalk`: one tick while all 240 walk at once (a goal 150 units ahead every 300 ms each, 8 goals a tick). Before and after the view of a walker worked out
every 100 units instead of every tick, with a mark on the entity in place of the set and `LookAt` only for the monsters that could take somebody
(`perf/walking-view`, 2026-12-23, this machine with other work on it, BenchmarkDotNet's short job: the direction):

| Case | Before | After |
|---|--:|--:|
| `Crowd.Crowd_AllWalk` | 31.5 ms | 4.8 ms |

- Before, each of the ~232 walkers had his view worked out among 2,040 on every tick (about 140 µs each).
- What is left is mostly the 960 monsters that chase the walkers: each new path of one is a move sent to the 240.

### On a runner of GitHub: the party finder and the copies of dungeons

These come from the benchmark on demand ([guide](../guide/guides/benchmarks.md)), 2026-12-23, with the same commit on both sides: what a case costs, not a comparison. They are the CPU time
of one call, the median of the rounds. **Do not compare them with the tables above:** it is another machine, with the background collector and the profile of the compiler off.

#### Party finder (PF-06, S2-83)

[Run 51201401481](https://github.com/1stc1t1z3n/pallasite/actions/runs/51201401481), commit `07f8881e3`, AMD EPYC 9V74, 44 rounds. 1,000 listings of parties of three for 50 bosses, 3,000
players in the world, and at 100 ticks a second: 200 windows and the 1,000 leaders asking every 10 s, ten changes a second, and a listing that ends and another that begins every 1.2 s.

| Case | One call | Limit |
|---|--:|--:|
| `PartyFinder.Finder_Tick(listings=0)` | 424 ns | |
| `PartyFinder.Finder_Tick(listings=1000)` | **8,389 ns** | 50,000 ns: **held**, six times below |
| `PartyFinder.Window_Open(listings=0)` | 2,211 ns | |
| `PartyFinder.Window_Open(listings=1000)` | 2,822 ns | |

- The run says "not judged: too much noise" of `Finder_Tick(listings=1000)`: the same code differed from itself by up to 2.2 %. That matters for a comparison of 5 %, not for a limit six times away.
- It is an average, as the limit is. A tick that does more than the others is not seen here.
- Without the tab of the drops, the checks of the packet handler and the network. A full page is serialized for each question of a window.
- The finder measured is the one in `main`: it already works in slices of 25 listings a tick, and nothing in its work changed since. Not worth another run until that changes.

#### Copies of dungeons (DG-09, first half)

[Run 51201410889](https://github.com/1stc1t1z3n/pallasite/actions/runs/51201410889), commit `5786fd3ec`, AMD EPYC 7763, 51 rounds, none of the cases with noise. **30 copies** in the middle of
a phase, each with **up to 60 monsters** alive (1,800 in all) and a wave of 20 every 5 s; with 8 players in each, 240 players, and one monster that dies every tick.

| Case | One call | Of a tick of 10 ms |
|---|--:|--:|
| `DungeonCopies.Runs_Step(players=0)`: the rules of the 30 copies | 1,000 ns | 0.01 % |
| `DungeonCopies.Runs_Step(players=8)` | 996 ns | 0.01 % |
| `DungeonCopies.Copies_Tick(players=0)`: the whole tick of the world | 26,734 ns | 0.3 % |
| `DungeonCopies.Copies_Tick(players=8)` | 77,547 ns | 0.8 % |

- **The limit of DG-09 is not decided by this.** It is 30 copies with 240 bots inside the targets of the tick (99 of 100 ticks under 20 ms, in the roadmap), and a stable memory after 500 openings.
  The players here stand still: their hits, skills and packets are the second half. What this says is that the copies, the monsters and the phases leave almost the whole tick for that.
- The first estimate of the design was 0.02 to 0.04 ms for 30 copies with idle monsters: 0.027 ms here.
- The phases are not in `main` yet (measured at `fbf1b40fc` of their branch). Worth another run if their rules change before that.

## Notes

- **`World_Tick` allocations (S1-82).** Before S1-82, the up to 87 B per tick came almost all from the NSubstitute substitutes, which record every call received. They were `IServerBase.Clock`, read on each mob move, and the `Send` of each connection. With 1000 mobs and 10 players, it was ~70 of ~71 B per tick.
- **What the server still allocates** is ~0,6 B per tick, all in mob moves:
  - one `CharacterMoveOut` (40 B) per move, shared by all players in view. The connection queues the object and serializes it later, so it cannot be reused without changing the network layer;
  - the quad tree subdividing where the mobs walk. It never merges nodes, so it grows with the area visited.

  `BenchmarkDotNet` rounds this to 1 B. `Game.Tests/Simulation/TickAllocationTests` guards this value in CI, with a ceiling of 0,8 B per tick.
- **Fix in S1-82:** the broadcast of mob movement (`MonsterEntity.Goto`) walked `NearbyEntities` through the interface and allocated an enumerator (~40 B) per move. It now walks the list directly.
- `Player_Move` (one player walking among others, with the move packet and the tick after it) only allocates its own `CharacterMoveOut` (40 B, shared by all players in view).
- `Deserialize_CharacterMoveFromStreamAsync` allocates 32 B per call: the `async` state machine.
