---
tags: [developer]
---

# Developer: Is it slower?

Rule 5 of the project: a change in the hot path (the tick, the broadcast, the packets) may not cost more than 5 %. Your own machine cannot tell: with other
programs open, the same code differs from itself by 10 % or more. So the comparison runs on a machine of GitHub where nothing else runs, when somebody asks.

## Ask for it

On GitHub: **Actions**, **Benchmark**, **Run workflow**. Or in a terminal:

```bash
gh workflow run benchmark.yml -f target=127
gh workflow run benchmark.yml -f target=perf/my-change -f cases="Kill Player_Move" -f minutes=20
```

| Field | What it is |
|---|---|
| `target` | a branch, or the number of a pull request |
| `cases` | parts of the names of the cases, with a space between them. Each part takes every case that has it in its name. Without it: the ones of the tick |
| `base` | what to compare with. Without it: the commit where the branch left `main`, so the difference is only the branch. The same as the target: what the cases cost, compared with nothing |
| `minutes` | how long to measure, 1 to 45. Without it: 40 |

Only who may write in the repository can start it. It runs with no secret and a token that only reads, and it writes no comment: copy the table to the pull request.

**This workflow never gets a secret, a token that writes, a cache or another trigger.** It runs the code of a branch, and all of those would be in the reach of that code.

**A pull request of a fork is refused.** Its code would run on our runner before anybody read it. Read it, push it to a branch here, and ask for that branch.

**The branch has to have this tool in it.** One that left `main` earlier is told so: join `main` in it first.

## Read the table

It is in the summary of the run and at the end of its log.

| Case | Base, one call | Base against itself | Target | |
|---|---:|---|---|---|
| Kill.Kill | 41,203 ns | +0.21 % [-0.40, +0.95] | +1.10 % [+0.52, +1.61] | within 5 % |

- **Base against itself** is the noise: the same build, run twice in each round. The numbers in brackets are the 95 % interval.
- **Target** is the change: above 0, it costs more.

| Verdict | What it means |
|---|---|
| within 5 % | the whole interval is below 5 % |
| slower than 5 % | the whole interval is above 5 % |
| not settled | the interval has 5 % inside it: ask for fewer cases, or for more minutes |
| not judged: too few rounds | fewer than 10: ask for fewer cases, or for more minutes |
| not judged: too much noise | the base against itself went over 2 %. Run it again |

There is a table for the **instructions**, when the machine counts them, and one for the **CPU time** of the thread. Instructions hardly have noise, but they do not see a
memory that is slower to reach. When the two disagree, the time is what the player feels.

## The cases

They are the benchmarks of `src/Tests/Game.Benchmarks`, each with its parameters. To see the names:

```bash
cd src
dotnet run --project Tests/Game.Benchmarks -c Release -- probe list
```

A new benchmark is a case by itself, with nothing to register. It is compared once it is in both builds, so a benchmark for a change goes in `main` before the change, or
in `base`. Five things to know:

- Benchmarks that return a `Task` are left out: they work on other threads, and here only one is measured. A `[GlobalSetup]` or `[GlobalCleanup]` that returns
  a task is awaited, outside what is measured, so its benchmarks are cases like any other.
- A `[GlobalSetup]` or `[GlobalCleanup]` with a `Target` is for those methods alone, and the one without is for the others, as in BenchmarkDotNet. `probe list` says
  the set-up of each case.
- A case is called until two passes in a row compile nothing new, and only then measured: the first case of a run otherwise pays for the compiler. One that never
  gets there stops the run.
- A name that finds no case stops the run, with every such name and the list of the cases; CI checks the default names of the workflow (`probe find`).
- One that repeats itself after some calls (a crowd that hits every 140 ticks) says so with `[ProbePeriod]`, to be measured in whole periods.
- `MarketTick` has the market off beside the market busy (20,000 listings, the searches, quotes and purchases that its limits allow for 240 accounts): the modes `Off`, `Idle`, `Search`, `Full`. At its setup it also runs ten seconds at 100 Hz and prints what one tick costs (mean, p50, p99, max) and how the requests were answered, so that a run of refusals cannot pass for a fast one. The cost of the database in it is the in-memory SQLite's, on the tick thread: a ceiling for `Full`.
- `MarketTick` on MySQL: start a MySQL on 127.0.0.1 (for example `docker run -d -p 127.0.0.1:33306:3306 -e MYSQL_ROOT_PASSWORD=bench -e MYSQL_DATABASE=bench mysql:9.7.2`) and set `PALLASITE_BENCH_MYSQL` to its connection string; the database must be empty at each run. It prints, for each call of the market's repository, how many started on the tick and the time before the call returns its task. The server's collector settings are the default (workstation, concurrent), the benchmark's too; `DOTNET_gcServer=1` in the environment shows the same run with the server collector.
- `dotnet Game.Benchmarks.dll gcprobe <crowd|mobcrowd|market> [seconds]` runs one of those worlds for a minute at 100 Hz in a process whose collector comes from the environment (`DOTNET_gcServer`, `DOTNET_gcConcurrent`, `DOTNET_GCDynamicAdaptationMode`, ...), and prints the time of a tick (p50, p99, p99.9, max), the collector's stop-the-world pauses (count, total, longest) and the memory. `gcprobe market` also takes `PALLASITE_BENCH_EVENING=1` (a full evening of a realm: 5 searches, 2 quotes and 1 purchase a second) and `PALLASITE_BENCH_ONLY=search|quote|open|buy` (one kind of request at the rate of `Full`, to divide the allocation by the rate); `marketoff|marketidle|marketsearch` are the other modes of the world, and the line prints the allocation a second. `gcprobe ctx` times a database context (a new scope with the repository and a query against one that is kept) on the database of `PALLASITE_BENCH_MYSQL`. `gcprobe sync` times what the sanctions' HTTP call runs on the caller's thread before it returns its task. `DOTNET_PROCESSOR_COUNT=4` and `DOTNET_GCHeapHardLimit=0x180000000` stand in for a small machine.
- `dotnet Game.Benchmarks.dll dungeonprobe [rounds] [seconds]` puts 20 dungeon runs at once (4 players and 60 monsters each) for some seconds of game time, ends them all and does it again (3 rounds of 60 s by default). It prints the time of a tick with no run and with the runs, and the managed heap before, during and after each round: the heap after a round must be back near the one before it. For a quiet machine.
- `dotnet Game.Benchmarks.dll ceiling [ticks] [places] [groups]` (groups is `Game:Respawn:MaxLeaderlessGroups`, 10 by default; 5 gives 21 monsters a place) measures the classic respawn at its ceiling of leaderless groups: a map of 1,000 places after one simulated hour in which only leaders die (every place then holds 42 monsters) against as many monsters in whole places, over 10,000 ticks of 10 ms, and the ceiling again with 100 walking players. Bounds: the cost of a tick for each monster +5 % at most against the whole places; the allocation for each monster step seen +10 % at most (a tick allocates one movement packet of about 40 bytes for each step somebody sees, so the bytes follow the monsters in view and a bare number per tick would not compare); p99 of a tick with walking players under half the interval. It exits with 1 only when the ceiling was not reached.
- `dotnet Pallasite.LoadTest.dll ceiling [--ceiling 10] [--places 1000] [--bots 100] [--window-seconds 120]` is the same ground on a real server with bots that walk: only the leaders are killed until no place fills, then the tick is timed. It prints one `CEILINGRUN` line.
- The threads of the collector are not tied to the cores (`Directory.Build.props`, since PR 361).
- The background collector and the profile of the compiler are off, because they make two runs of the same code different. A server has them on, so these numbers compare
  two builds and are not the speed of a server.

For the time and the memory of one build, use BenchmarkDotNet as before: [reference results](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/reports/reference-benchmarks.md).

## On your machine

To try a case, or the tool itself. It will most often judge nothing, and that is right.

```bash
TARGET=HEAD BASE=origin/main CASES="Kill" MINUTES=2 bash .github/bench/run.sh
```
