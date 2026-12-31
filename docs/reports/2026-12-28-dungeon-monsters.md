# The tick with 10,000 dungeon monsters

`Game:Dungeons:MaxMonstersOfCopies` is 6,000 by default and was measured up to 6,500 monsters ([dungeon pieces](../design/dungeons/dungeon-pieces.md), P3). This page is a first look at about 10,000 (backlog S2-125). **It is not finished:** the machine was not quiet, there is one usable run of each size, and no size was run twice.

**In short:** the default of 6,000 stays. Two quiet runs of 8 copies are owed before anybody raises it.

## Method

- Server and headless bots in one process, on the E2E test server (loopback, test database). Release build, server GC, .NET 11, `Game:TickRate` 100, so a tick has 10 ms.
- One machine: AMD Ryzen AI 9 365 (10 cores, 20 threads), 32 GB, Windows 11.
- Copies of one dungeon with 8 players each and 1,300 monsters of one kind (vnum 101), all put next to the entry. The players stand at one point, do not strike and cannot die (their life is filled again every 200 ms).
- Every monster gets a target through a hit of 1 point. One that loses it gets it again within 2 seconds.
- The window is 60 seconds, 20 seconds after the last copy opened. Tick times are the server's own `TickDuration`; bytes are those of one player.
- For each tick above 8 ms the run noted the garbage collections and how long the tick thread had had a processor (`QueryThreadCycleTime`).
- "Machine busy" is all the processors over the window. The server and the bots took about 0.3 of a processor, under 2 % of it.
- The harness is a throwaway test and is not in the repository.

## Results

| copies | monsters | tick p50 / p99 / max, ms | ticks above 10 ms | ticks in 60 s (6,000 expected) | KiB/s for a player | machine busy | |
|---|---|---|---|---|---|---|---|
| 5 | 6,500 | 0.70 / 1.81 / 10.3 | 1 | 6,000 | 18.0 | 29 % | the quietest |
| 8 | 10,400 | 1.17 / 3.93 / 35.3 | 17 | 5,932 | 18.0 | 43 % | other work ran |
| 10 | 13,000 | 2.11 / 20.2 / 62.3 | 136 | 5,471 | 15.8 | 69 % | **disturbed, not usable** |

What else ran: builds and tests of other work on the same machine. The run did not record which of them ran in which window. It was 21 to 25 % busy before the copies of each of the three runs opened, so "quiet" is the best this machine gave that day, not an idle one.

An earlier run of 5 copies on a busier machine (43 %) had p99 7.2 ms, max 34 ms and 33 ticks above 10 ms. The same server and the same monsters: at this size the load of the machine decides the tail.

## The long ticks

- **In the steady window they were the tick thread waiting for a processor.** With 8 copies, the longest tick took 35.3 ms and the thread had run 1.7 ms of them. All 23 ticks above 8 ms were so, and in none did a garbage collection account for the time. With 10 copies 161 of 178 were so.
- **The 34 to 36 ms while copies open are not explained.** Every size showed them. The harness gives the 1,300 monsters of a copy their targets in one tick, which a real floor does not do, and the run did not note the thread's time there. It can be the harness, the opening of the copy or the machine.

## Bytes

A player of a full copy gets about 18 KiB a second. The first player of a copy got about 205 KiB from the click on the guard until 5 seconds after the floor was full, which holds 5 seconds of the steady traffic.

## What is owed

- Two runs of 8 copies on a quiet machine. Raise the limit only if both keep p99 well under the 10 ms of a tick.
- The time of the opening of a copy without the harness's hits in the same tick.
- More than 10,000 monsters, up to where the tick passes its budget. The run of 10 copies does not say where that is.
