# The garbage collector: which setting stops the server for the shortest time

The server will run on a small machine that it shares with the database, so memory counts as much as the pause. Four settings were compared on one build, two rounds in turns.

**In short:** the **workstation collector, concurrent** (what `Executables/Game` already runs) has the shortest longest pause and uses the least memory, in both rounds and both worlds. It pauses far more often, and for twice as long in all. So `Game` stays as it is, and `Executables/Single`, which ran the server collector because of its SDK, is set to the workstation collector too.

| | Setting | Heaps |
|---|---|---:|
| **A** | workstation, concurrent (`DOTNET_gcServer=0`), as `Executables/Game` runs | 1 |
| **B** | server, DATAS on (`DOTNET_gcServer=1`), as `Executables/Single` ran | up to 4 |
| **C** | server, DATAS off (`DOTNET_GCDynamicAdaptationMode=0`) | 4 |
| **D** | as C with `DOTNET_GCHeapCount=2` | 2 |

## Method

- 2026-12-30, AMD Ryzen AI 9 365 (10 cores / 20 threads), 31 GB of RAM visible, Windows 11, .NET SDK 11.0.101, Release, `GCNoAffinitize`. No build or test of anyone else ran.
- The server is a process of its own; only it got the setting and `DOTNET_PROCESSOR_COUNT=4`. The bots ran in another process on the same machine.
- Every pause is measured by the server from the runtime's events, from the stop of the threads to their restart. Each run printed the settings the server really had.
- **Ceiling world** (`Pallasite.LoadTest ceiling --ceiling 10`): 42,000 monsters and 100 walking bots, 120 s timed. That world allocates about 1 MB/s and collects two or three times in 120 s, so **the server also allocated 100 MB/s of made-up garbage** during the window: 256-byte objects, one in 20 kept a few seconds (about 25 MB alive).
- **Guild war** (`Pallasite.LoadTest guildwar --watchers 100 --fight-seconds 10`): 200 fighters and 100 watchers, the game's own allocation. The enter step (about 5 s) is the one that allocates most.

Each cell below is round 1 / round 2.

## Ceiling world, the 120 s with the made-up allocation

| | A | B | C | D |
|---|---:|---:|---:|---:|
| Pauses, gen0 | 1152 / 1152 | 144 / 145 | 14 / 14 | 40 / 43 |
| Pauses, gen1 | 375 / 375 | 46 / 45 | 9 / 10 | 12 / 11 |
| Pauses, background gen2 | 12 / 12 | 9 / 9 | 1 / 1 | 4 / 3 |
| Longest, gen0, ms | 6.1 / 5.9 | 10.9 / 26.3 | 16.6 / 16.0 | 19.9 / 23.0 |
| **Longest, gen1, ms** | **3.2 / 3.4** | **62.5 / 59.9** | **67.2 / 64.2** | **44.2 / 47.2** |
| Longest, background, ms | 1.4 / 1.2 | 1.1 / 1.6 | 2.9 / 2.7 | 7.9 / 7.9 |
| All pauses together, ms | 1802 / 1799 | 951 / 968 | 382 / 390 | 535 / 521 |
| Tick p99, ms | 2.75 / 2.27 | 2.08 / 1.77 | 1.91 / 1.85 | 1.88 / 1.80 |
| Longest tick, ms | 7.3 / 3.9 | 9.3 / 8.6 | 69.3 / 66.7 | 17.0 / 15.6 |
| Peak working set, MB | 441 / 451 | 450 / 450 | 1183 / 1151 | 865 / 866 |
| Peak private memory, MB | 331 / 340 | 352 / 352 | 1105 / 1056 | 755 / 768 |
| Peak committed by the collector, MB | 295 / 301 | 304 / 303 | 1031 / 994 | 702 / 714 |

The longest tick says only whether a long pause happened to fall inside a tick: one that falls between two ticks delays the next and is not in it. Read the pauses.

Over the whole run (start, filling and window) the longest pause was 18.1 / 19.8 ms (A), 62.5 / 59.9 (B), 67.2 / 64.2 (C) and 60.1 / 60.0 (D).

## Guild war

| | A | B | C | D |
|---|---:|---:|---:|---:|
| Enter step: pauses gen0, gen1 | 40, 8 / 40, 7 | 10, 0 / 11, 0 | 2, 0 / 1, 0 | 3, 0 / 3, 0 |
| Enter step: longest pause, ms | 6.2 / 6.5 | 9.1 / 8.7 | 14.3 / 14.5 | 12.6 / 13.6 |
| Enter step: tick p99, ms | 5.19 / 5.06 | 5.31 / 5.36 | 4.57 / 4.03 | 4.38 / 4.60 |
| Enter step: longest tick, ms | 6.9 / 12.9 | 9.6 / 8.8 | 6.5 / 6.5 | 12.0 / 6.9 |
| Fight: tick p99, ms | 1.44 / 1.45 | 1.40 / 1.42 | 1.36 / 1.34 | 1.41 / 1.24 |
| Whole run: longest pause gen0, ms | 6.0 / 7.4 | 27.7 / 24.8 | 14.3 / 16.9 | 21.1 / 16.7 |
| Whole run: longest pause gen1, ms | 18.3 / 17.6 | 22.6 / 23.6 | 30.5 / 25.9 | 22.3 / 28.5 |
| Whole run: longest pause gen2 or background, ms | 18.6 / 17.8 | 5.8 / 6.2 | 2.8 / 2.8 | 0.6 / 3.4 |
| **Whole run: longest pause, ms** | **18.6 / 17.8** | **27.7 / 24.8** | **30.5 / 25.9** | **22.3 / 28.5** |
| Whole run: all pauses together, ms | 680 / 677 | 388 / 380 | 114 / 118 | 149 / 152 |
| Peak working set, MB | 278 / 280 | 336 / 335 | 545 / 552 | 416 / 416 |

## What it decides

- **Longest pause:** A is the shortest in both rounds and both worlds. Against B the difference is large with the made-up allocation (3 to 6 ms against 60) and small in the guild war (19 ms against 25 to 28).
- **Memory:** A uses the least. C and D cost 140 to 740 MB more than A.
- **The price of A:** about twice the time of B in pauses all together (1.8 s of 120 s, 1.5 %, at 100 MB/s), and a tick p99 up to 1 ms higher in the ceiling world. In the guild war's fight the p99 is the same as the others'; at the enter step C and D are lower, by up to 1.2 ms.
- **So:** `Executables/Game` changes nothing. `Executables/Single` gets `ServerGarbageCollection` `false` in its project, so both run the same collector. A realm can still choose the other with `DOTNET_gcServer=1` in the environment of the process ([collector settings](../guide/guides/market-before-turning-on.md#the-garbage-collector-on-a-small-machine)).

## Limits

- The allocation of the ceiling world is made up, and how much of it survives decides how long a gen1 pause takes. The guild war is the only real load here, and its enter step has few collections with B, C and D.
- Four processors are what the runtime believes it has. Its threads could run on any of the 20, so this is not a small machine. No limit on memory was set, and no database competed for memory or processor.
- The bots ran on the same machine as the server, and Windows is not the Linux of the container.
- Two rounds of each.
- The market was not on. Its page measured a busy market (`gcprobe market`) and there the server collector with DATAS off had the shorter longest pause (15.6 ms against 30), at about 300 MB more. That was not repeated here: a realm with a busy market should read both.
