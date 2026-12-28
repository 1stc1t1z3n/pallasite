# Backlog

This is the backlog of Pallasite, a Metin2 server in C# / .NET. It lists what is still to do. What was finished in this repository is a table with its pull request numbers ("Done in this repository"); what was finished before the move is a short summary at the end ("Done before the move"), with a link to the old public repository, [1stc1t1z3n/quantum-core-x](https://github.com/1stc1t1z3n/quantum-core-x). The IDs (S0, S1, S2, F2, CT, DG, QM, QC, BAL, AR) are kept, so every reference in the documents still holds.

Statuses: `to do` · `in progress` · `in review` · `done` · `postponed`. Estimate: XS (under 2 h), S (up to 1 day), M (2–3 days), L (1 week).

Code PRs do not touch this file: the owner says the item and its status in the PR description. The `producer` updates the statuses in a batch, in a `docs/...` PR, after the merges, checked against `gh pr list` (done = PR merged into `main`; in review = PR open). See `CLAUDE.md`, "Workflow". Priority order, from the tech lead: stability > security > performance > features.

## Next two weeks (server)

Goal: finish what is in review, close the ends of the quests and the first dungeon, and prove what is built before more is added. Stability comes first in each week. Sizes as in the tables below.

| # | Items | Owner | Why |
|---|---|---|---|
| 1 | What is in review: PR 606 (S2-122) and 608 (S2-70) | persistence-engineer, devops-sre | Built |
| 2 | S2-119 (the load of the tower and the respawn ceiling) | qa-performance | The respawn ceiling is owed before the next release |
| 3 | KW-8: the run with 300 players on a quiet machine | qa-performance | The kingdom war is written and stays off until this number is in |
| 4 | S0-13: the checks with a real client | client-engineer | Much is built that nobody has seen on a screen |
| 5 | S2-54 (the staff member who watches, being built) and S2-114 | gameplay-engineer, security-engineer, qa-automation | What staff and players cannot see or check today |
| 6 | DG-04, DG-08, DG-21 (the load of the tower) and DG-26 (the whole runs on test files) | gameplay-engineer, protocol-engineer, qa-automation, qa-performance | The place, the connection and the load are what is left |
| 7 | CG-02 (what is left of the use items) | gameplay-engineer | What a classic player still misses |
| 8 | QM-07 (end to end) and QC-09 | gameplay-engineer, protocol-engineer | Close the ends of the quests |
| 9 | S2-100, S2-102 and S2-104 | gameplay-engineer, tech-lead, devops-sre | Small guards that keep the tick and the image safe |
| 10 | S2-57 and S2-55: retention of `Movements`, and the operations guide | persistence-engineer, devops-sre | Before real players: how much the log grows, and how many processes a channel may be |

Not in the list, but near: S2-77 and S2-93, S2-90 and S2-96, CT-01, S2-115 (before a second channel), PF-03 and PF-06 (party finder), C2 (channels), S2-75 (before S2-59), S2-59 (load test on a quiet machine).

### For the owner to decide

Game behaviour is decided (27/12, see "Decisions"): defaults follow the original game; ideas of our own are options, off, and wait for a later branch. Still open:

- CG-16: the fifth class, yes or no.
- S2-58: the contact address for the documents.

Not game rules, still needed from the owner: a time slot with the machine idle (S2-59, S1-59), and whether to keep the proposal to the upstream project (S1-07).

## Stability and security

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S0-02 | Confirm on the real client: login, inventory (4 pages + equipment), skills/affects, party, whisper, target with HP, appearance when taking off the armor | client-engineer | S | Checklist in `docs/qa/` with screenshots. Confirm whether party and whisper are really there. When taking off the armor, `PlayerEntity` sets `BodyPart = 0` and loses the appearance | to do. Includes **real client traffic capture** to decide Attack (8 vs 48 bytes), AttackBroadcast 0xDC, HackCheck (256) and ShopItem price (4 bytes): see `docs/qa/reference-client-validation.md` |
| S0-09 | Byte tests of the fork's packets with the original's sizes (`docs/qa/reference-client-validation.md`): SyncPosition, Affect*, Party*, Pvp, ItemDestroy, FlyTargeting, HackCheck, Shoot, TargetInfoLoad, ShopItem | protocol-engineer | M | One test per packet in `Tests/Core.Tests` with the expected size; the ShopItem test stops being tautological | in progress: `Tests/Core.Tests/OriginalPacketSizeTests.cs` has 27 tests for 26 packet types, all green. Each checks the total size, the header, the sub-header and the sequence byte in the CG packets against literals from the original, and the field offsets. HackCheck and ShopItem are missing, left for after the real client capture (S0-02); Attack and AttackBroadcast likewise |
| S0-11 | Headless client `PacketLog` with a limit (configurable maximum count, drops the oldest) | protocol-engineer | S | Test: after N+1000 packets the log has at most N entries; 250 bots for 1 h without `PacketLog` memory growth (needed for S0-06) | to do |
| S0-12 | Capture the login of the original client against our server with the cipher off, and the 0xFB/0xFA key exchange, as test vectors (ADR-002) | protocol-engineer | S | A note in `docs/qa/` with the result; the vectors in a byte test | to do |
| S1-01 | Per-connection input queue (bounded `Channel<T>`) and running the handlers inside the tick | server-core-engineer | L | No handler runs outside the simulation thread (assert in debug); scenario "250 bots entering and leaving the field of view for 30 min" without disconnections | in progress: step 1 (tick on a dedicated thread) and step 2 (S1-60) are done. Only S1-59 is missing: the real run of 250 bots for 30 min, only with the owner at the PC |
| S1-07 | Propose ADR-001 to the upstream project (discussion in its issues) before implementing S1-01 | tech-lead | S | Comment posted (with the owner's approval) and the maintainer's reply recorded in the ADR | in progress: comment posted, waiting for the maintainer. The owner decides whether this is still worth keeping now that Pallasite is a separate repository |
| S1-27 | Headless client: the comment of `CreateOrSelectCharacterAsync` says the kingdom can be chosen by sending one beforehand, but the method sends its own | protocol-engineer | S | Comment and behavior aligned (or a kingdom parameter), with a test if the behavior changes | to do |
| S1-52 | Limit on the number of elements of dynamic arrays (of elements that are not bytes) in the code generated by `DeserializeGenerator.cs` (`ponytail:` in the code), like the `CheckSize` of the bytes path. Only when an incoming packet uses them | protocol-engineer | S | Test: an incoming packet with a count above the limit closes the connection without allocating the array; valid counts keep being read | to do (waiting for an incoming packet that uses it) |
| S1-56 | `docs/docs/Configuration/game.md`, `Drops` section: the `OwnershipSeconds` description still says the owner's party picks up during ownership, but delivery to the party was removed | gameplay-engineer | S | The `OwnershipSeconds` description matches the code and its tests (during ownership only the owner picks up) | to do |
| S1-57 | LoadTest `Serve.cs`: the temporary folder `qc-loadtest-*` is left behind when startup fails; put the startup and the run in a `try/finally` | qa-performance | S | With startup failing (e.g. port in use), the temporary folder is deleted; the normal path stays the same | to do |
| S1-96 | **Low priority.** `ClearPassiveAffects` does not cancel the events of the removed passives. Today it has no effect | gameplay-engineer | S | Test: after `ClearPassiveAffects`, no event of the removed passives is left in the `EventSystem` | to do |
| S1-110 | **Low priority.** Test of an invalid reload with the monitor already resolved: the callback throws `AggregateException` on the reload thread | server-core-engineer | S | Test that reproduces the case; the callback stops throwing on the reload thread and logs the error | to do |
| S1-113 | **Low priority.** The "read before spending" mutants of the book are only caught by the fixed tests; improve the property test to catch them too | qa-automation | S | With the order inverted in the code, the property test fails | to do |
| S1-133 | **Low priority.** Clear the cache of renamed players, only if some plugin reads `player:{id}` | persistence-engineer | S | Decision in the PR after looking for the readers; if there are any, a test: after renaming, the cache does not have the old name | to do |
| S1-134 | **Priority P3.** Validate the content of the item link in chat (the item exists and belongs to the player), an improvement the original does not make | security-engineer | S | Test: a link to an item the player does not have is refused or cleaned; a right link passes | to do |
| S1-136 | **Medium priority.** New character: `PlayerManager` (~line 146) puts the appearance/shape choice in `BodyPart`, but `BodyPart` must hold the armor's vnum. Investigate in the original the `part_base` and the `part_main` | gameplay-engineer | S | Decision in the PR with the original's reference; test: a new character has the right `BodyPart` and the appearance stays right | to do |
| S1-142 | Warp support in the headless client (receive the `Warp` and enter the new map again), to test a warp end to end in the E2Es | protocol-engineer | M | E2E scenario: a bot warps to another map, receives the `Warp`, enters the new map and the saved position is the destination's | to do |
| S1-147 | Give-up rules of aggressive monsters: the 15 s count from the last hit the monster took, not from the one it dealt. Decide whether that is what we want. Add a test only for the 5000 rule and the case of two attackers in a row | balance-designer (the rule), gameplay-engineer (the code) | S | Decision recorded in the PR; test only of the 5000 rule; test with two attackers in a row | to do |
| S2-14 | TLS on internal connections (auth/game, MySQL, Valkey), option C of ADR-002 | devops-sre | S | Configuration documented and tested in Aspire | to do |
| S2-28 | **Priority P1.** Signed release manifest | devops-sre | M | The manifest is signed and verified; an altered manifest is refused; keys per realm; required-cipher indication; version that only goes up; short validity; documentation of the format | in progress: the server side is done (manifest and ECDSA P-256 signature, library in `Pallasite.Protocol`, the `manifest` tool, the headless client reads keys and mode from it; design in `docs/plan/ADR-006-signed-manifest.md`). Left: a check of the private key permissions on Linux |
| S2-93 | The builder and the updater of a release, in the phases of ADR-009 (the public part only): packs and index (done, PR 183), the steps of an updater and its phases (PR 189, 198, done); what ADR-009 leaves open is a priority per file, files above 1 GiB and cleaning unused packs | devops-sre | L | A release is built and updated from a folder in one run; an updater that is cut goes on; a hostile file server cannot write outside the folder; the open points of the ADR have a decision | in progress: the builder is left, with the open points of the ADR |
| S2-41 | **Low priority.** The "sync N" line of the bot's `SyncAsync` does not say which bot it is from; add the bot's identifier | qa-automation | S | The log line identifies the bot; no test changes result | to do |
| S2-44 | `CommandTeleportToAsync` failed once in 1429 tests and passed 182 repetitions in a row; cause still to be found | qa-automation | S | Cause in the PR and a test that shows it failing before the fix; 200 green repetitions in a row | to do |
| S2-45 | **Low priority (docs).** The line "Rotation with `next`: only after the manifest" in ADR-005 is out of date since the manifest went in | tech-lead | S | ADR-005 says what rotation already does and what is missing | to do |
| S2-55 | Operations guide: each channel runs as one process only, and only one login process runs the email worker (its rows have no claim) (its world state is in the memory of that process). How to start several channels, their ports and ids, and what goes wrong with two copies of one channel | devops-sre | S | Guide in `docs/docs/` reviewed against `Executables/`; the server refuses to start a second copy of the same channel id on the same cache, with a clear message | in progress: the channels are configured (PR 132, C1a) and a failed claim is tried again (PR 140, in review); the server refuses a second process with the same core id (PR 67, exit code 78); the guide is left |
| S2-57 | Retention of the `Movements` table in production: how long it is kept, how old rows are archived or removed without breaking the append-only rule, and the size to expect per 1000 players | persistence-engineer | S | A written policy, a configurable setting and a command or job; a test that pruning keeps recent rows and never changes a row it keeps | in progress: the setting and the job in small batches are done (PR 74, 88, 106, default: nothing deleted); the written policy and the size per 1000 players are left |
| S2-58 | Contact address in `docs/` (security and conduct documents): put in the real one | devops-sre | S | No placeholder address left in the repository | to do (needs the address from the owner) |
| S2-70 | The CI check that starts the Docker image starts the auth image too, not only the game's | devops-sre | S | CI starts both images and fails if either ends at once; a deliberately broken auth image turns the job red | in review (PR 608) |
| S2-115 | Tech debt: a guild skill cast reaches only the members on the caster's game process, while the spirit and the wait are paid by the whole guild. Carry the cast to the other processes through `IGuildSync` before more than one channel runs | gameplay-engineer | M | A test on two processes: a member on the other one receives the effect once, and it ends with the war; with one process nothing changes | to do |
| S2-119 | Measurements still owed on a quiet machine: the load of the tower, 30 copies (PR 472), and the respawn ceiling with walking players (PR 456, 466). The last one before the next release: if the tick p99 is over 5 ms, the ceiling of groups without a leader goes from 10 to 5 | qa-performance | M | Numbers in `docs/perf/`, against `main` in alternating runs; the ceiling decided by its number | to do: the love points (PR 426) and the quest language (PR 444) are measured and settled (PR 593) |
| S2-122 | A durable record of what a staff command changed. The command itself is already stored (who, what, the target and the outcome, S2-49); what it did is only a line of the server's log: the state of an event before and after, how far a prize got, the hold on an account before a market decision | persistence-engineer (with security-engineer) | S | The record of the command holds what changed, written off the tick; a test per command that changes an event or an account; the operator can read it where he reads the commands today | in review (PR 606) |

## Performance and load

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S1-46 | Explicit GC configuration, the same in `Game`, `Single` and the LoadTest, chosen by measurement: concurrent Workstation, Server with DATAS, Server without DATAS (`docs/research/technologies-2026-12.md`, section 2). Runs only with the owner at the PC (high load) | qa-performance | S | Report in `docs/qa/` with the three configurations at 250 bots (tick p99/max, period, GC pauses); `Game`, `Single` and LoadTest with the same choice | to do |
| S1-59 | Before/after measurement of the tick on a dedicated thread (S1-01 step 1): LoadTest with 50/100/250 bots, 5 min, `--concurrent-logins 1`, before and after the dedicated tick thread. Includes the repeat of the 250 bots left over from S0-06. Only with the owner at the PC | qa-performance | S | Report in `docs/qa/` with the tick period p50/p99/max, the `TickDuration` and `TicksLate` before and after; expected: period p50 near 10 ms and p99 below 43/56/100 ms | to do |
| S1-74 | **Low priority.** `InlineArray` in the write-behind `ItemOp`, to remove the allocation of arrays per operation. Only with a before and after benchmark | persistence-engineer | S | Write-behind benchmark before/after in the PR; no regression and with fewer allocations; write-behind and S1-48 tests green | to do |
| S1-83 | **Low priority.** Measure `Serialize_ShopOpen` with `--job medium`: with `--job short` the error is 3× the mean. Note: the 5 % A/B (rule 5) only holds with an idle machine and `--job medium` | qa-performance | S | Result with `--job medium` in `docs/perf/reference-benchmarks.md`, with an error below the mean; the A/B note in the same file | to do |
| S1-92 | **Low priority.** Each monster step that somebody sees allocates one movement packet (`CharacterMoveOut`, 40 B) that cannot be reused, because `Send` serializes later. Requires changing the network layer; joins S2-01. **Tried (branch `pf/mob-moves`, kept unpublished):** the packet came from a pool and went back once every connection had written it (one release per connection, the sender's count set once after its loop). It reached 0 B per move, but `MonsterMoveBenchmark` (13 alternated pairs against main) measured +40 % time at 10 players (median 195 to 272 ns) and +42 % at 50 (657 to 931 ns): one atomic operation per receiver costs more than 40 B of short-lived garbage. To try again, one of these must hold: the broadcast serializes the packet once for all its receivers (a shared byte buffer, S2-01), or the connections copy the bytes at `Send` time, so no object outlives the tick | server-core-engineer | M | Mob movement benchmark without the per-packet allocation, and no more than 5 % slower; the byte-by-byte tests of `CharacterMoveOut` stay green | to do, low priority: pool it only if a cheap way turns up (the first try cost +40 % time) |
| S1-122 | **Low priority.** Reuse the `DamageInfo` and the `AttackBroadcast` (ownership of the packets goes to the `Connection`) | server-core-engineer | S | Attack benchmark without per-hit allocations; byte-by-byte tests of the two packets green | to do |
| S2-01 | Batched sending per tick, coalescing by VID (only the last state of each entity) and output throttling; end of the per-connection send thread. Reading: one read per batch with a fixed buffer per connection, instead of the planned `PipeReader`: a backpressure cap (e.g. 64 KiB / 32 KiB) and the maximum of 4096 checked before asking for the body; sending with one write per connection per tick | server-core-engineer (with protocol-engineer) | M | Bytes/CPU per player measured before and after; the client lag stops growing with play time; the S1-06 tests stay green with buffered reading | in progress: done the batched sending per tick in a single write per connection (`Hosting:MaxQueuedSendBytes`) and the reading with one buffer per connection (64 movements together from 3.37 to 0.46 us per packet). `System.IO.Pipelines` was not used: the prototype gained little. Missing: coalescing by VID (postponed until the load test), throttling and measurement under real load. Batched sending worsens the p99 at 20 × 200 (from ~127 to ~190 us) and the mean at 20 × 50 (from ~15 to ~28 us), with an exception to the 5 % rule accepted by the project owner; the measurement with bots is missing |
| S2-02 | Dictionary by VID and sectree; AI near players; configurable tick | server-core-engineer | L | 500 bots, tick p99 < 20 ms | in progress: done the sleep of idle monsters, the dictionary by VID (`GetEntity` with 4000 monsters from 1.47 us to 2.9 ns), the configurable tick (`Game:TickRate`, 25 to 100, 100 by default) and the timer fallback. Respawn only near players was measured and dropped (under 1 % of the tick). An empty map now costs almost nothing (PR 397). Missing: the measurement with 500 bots (S2-59) |
| S2-15 | Try the .NET 11 async runtime in a PR that only touches `Directory.Build.props` (`docs/research/technologies-2026-12.md`, section 1). The report uses two different switches: `<Features>runtime-async=on</Features>` to turn it on and `<UseRuntimeAsync>false</UseRuntimeAsync>` to go back. The PR confirms which one the `global.json` SDK accepts and uses the same one both ways | qa-performance | S | LoadTest before/after with allocation/s and GC; the switch used is confirmed in the PR and turning it off goes back to the previous behavior; decision in the PR | to do |
| S2-46 | Repeat the cipher-on benchmark (`CipherBenchmark`) with an idle machine; the values taken so far come from a short noisy run | qa-performance | S | Table with the cipher on and off, in alternating pairs, with a 95 % interval; no regression above 5 % with the cipher off | to do |
| S2-59 | Load test on a quiet machine, with the owner away from it: 50/100/250/500 bots, cipher off and on, one run each. Gives the pending numbers of S1-59, S2-01, S2-02 and S2-46 | qa-performance | S | Report in `docs/qa/` with tick period p50/p99/max, `TickDuration`, `TicksLate`, bytes and CPU per player; tick p99 below 20 ms with 500 bots | to do |
| KW-8 | The load of the kingdom war: 300 players in one view fighting with skills (`docs/design/kingdom-war.md`, sections 3 and 9) | qa-performance | M | The tick (median and longest) and the bytes in `docs/perf/`, on a quiet machine; a decision on the number of places; before the event is switched on for players | in progress: the load test has the run that measures each step of a war (PR 534), tried only with a small number of bots; the run with 300 players is to do |
| S2-125 | **Low priority.** The load of about 10,000 dungeon monsters living at once: the limit of the server (PR 586) is soft and was measured up to 6,500 | qa-performance | S | The tick (median, p99, longest) and the bytes in `docs/perf/` with about 10,000 monsters chasing; the default of `Game:Dungeons:MaxMonstersOfCopies` kept or changed by that number | to do |
| S2-75 | Kill benchmark and reference benchmarks of the tick, main against PR 83 (`IFeature` and the events), on a quiet machine. First main against itself, to show a noise below 2 %. Asked by the tech-lead with PR 83: its cost of a whole kill was not settled (+3 to +6 % with a noise of about 10 %) | qa-performance | S | The on-demand run for pull requests is S2-80. Numbers in `docs/perf/reference-benchmarks.md`; main against itself under 2 %; run before the load test S2-59; PR 83 is merged: above 5 % with no feature turned on counts as a regression of PR 83 and is fixed first | to do |
| S2-77 | Allocation of each hit in the attack path: find what is allocated per hit (from the tech-lead's review of PR 110) and remove it, with the pools or reused buffers of rule 5 | server-core-engineer | S | Measured with `MobCrowdAttackBenchmark` and a benchmark of one hit of a player: the bytes per tick do not grow with the number of hits; the attack benchmarks do not regress by more than 5 %. S only if the cause is local to the attack path; if not, the item is split before it starts | to do |
| S2-90 | An idea of our own, off, for later. The market under load, with its flows on three databases, and the guide for turning it on. A pool of database contexts was looked at and decided against (ADR-003, PR 253). Done: the tests of several buyers and of a stop in a purchase, the flows on SQLite, MySQL and PostgreSQL, the guide and a pool for the market's database calls (PR 196, 197, 207). Two buyers at once on MySQL no longer end in a deadlock (PR 248), the evening's rate and the collector on a small machine are in the guide (PR 234), and the MySQL version is asked once (PR 233, 249). The sanctions call also leaves the tick and a probe of the collector is in (PR 212). Left: the aim for the tick is met only with the server's own collector, which is being studied. The market stays off until this is done | qa-performance (with devops-sre) | M | A run with bots that list, search, buy and collect on MySQL: no lost or doubled item or yang, the tick within its targets; the guide says the settings, the sanctions service it needs and what to watch | in progress |

## Protocol and client compatibility

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-21 | Anti-cheat CG packets without a handler: 116 and 200–204. Read with the client's size and decide, packet by packet, what is checked | security-engineer | S | Byte-by-byte test of each; decision per packet in the PR; E2E: the normal client sends them and is not disconnected | to do. The packets are read (PR 1); what is checked, packet by packet, is still to decide |
| S2-22 | `ENABLE_*` fields active in the client and still to be handled: `ITEM_DROP` 12 with the cheque, `MYSHOP` 55 with the days and the cheque of each item, `PRIVATESHOP_SEARCH` with the minimum and maximum cheque. Goes in when these packets are registered (S2-18, S2-20) | protocol-engineer | S | Byte-by-byte tests with the conditional fields, compared with the client's layout | to do |
| S2-23 | `TPacketGCShop` (GC 0x26): the subheaders END 1, UPDATE_ITEM 2, UPDATE_PRICE 3, OK 4, SOLDOUT 6, INVALID_POS 8, SOLD_OUT 9, START_EX 10, NOT_ENOUGH_MONEY_EX 11 and the cheque ones 12/13 are missing; on the CG side (0x32) `SELL` 2 is missing | protocol-engineer (with gameplay-engineer) | M | Byte-by-byte test per subheader (rule 4); E2E: selling through `SELL` 2 works, and buying the last item of a limited shop sends the SOLDOUT | to do |
| S2-30 | **Priority P2.** `TIME_SYNC`: synchronize the client's clock with the server's | protocol-engineer | S | Byte-by-byte test of the packet (rule 4); E2E: the headless client receives and applies the time | in progress: built, the client is given the date on entering the game (PR 605); left: a countdown seen with a real client |
| S2-31 | **Priority P3.** Crash reports: receive and store the reports sent by the client | devops-sre | M | Documented endpoint; the reports are stored without personal data; size and cadence limit | to do (see S2-69 for the user name) |
| S2-69 | Crash reports without the user's name: paths and messages in a report are cleaned of the user name and the machine name before they are stored. Depends on S2-31 | devops-sre | S | A test with a report that has a home folder path stores none of it; nothing else in the report changes | to do |
| S2-36 | Layout of Attack CG 0x02 (48 bytes in the fork, 8 in the upstream project) and AttackBroadcast GC 0xDC: decide with the real client traffic capture of S0-02, as in ADR-002 (already noted in `docs/qa/reference-client-validation.md`). Depends on S0-02 | protocol-engineer | S | Decision in the PR and in `reference-client-validation.md`; byte-by-byte test of the chosen layout (rule 4) | in progress: the table of the packets of newer clients and the option `Game:Battle:AttackBroadcast` (`All`, `NewerClients`, `Off`) are done (PR 166); the capture of S0-02 decides the default |
| S2-116 | **Priority P3.** Client text for upgrade window type 5 (the magic stone: a failure leaves the item as it was). The server sends type 5 and the client has no text of its own for it | client-engineer | S | The window of a real client says that the item stays as it is on a failure; the other types read as before | to do |
| S0-13 | Checks with a real client, as each pull request lists them under "Not checked": [pull requests 381 to 605](https://github.com/1stc1t1z3n/pallasite/pulls?q=is%3Apr) | client-engineer | S | Each listed point of the merged pull requests is seen and noted in `docs/qa/`, with a row for each fault; the points of an open one wait for its merge | to do |

## Player texts and languages

Done: the account language, `/language` and compile-checked texts. To do: move what is still in the code.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-52 | Quest texts built from quest data, on top of `Texts` (pt and en): dialogues, letters, counters and rewards come from the quest data, not from one text per sentence in the code. QM-10 uses it. Depends on S2-51 | gameplay-engineer | S | A quest in the data shows its text in both languages; the limits of `writing-guide.md` (50 per line, 28 in the title, 16 in the counter) are checked by a test | to do |

## Server features (old-school parity first)

Phase 2 spec: `docs/design/client-systems.md` (`game-designer`, 20 Dec 2026). Each item that touches packets brings byte-by-byte tests in `Tests/Core.Tests` with the C++ struct (rule 4) and each feature a headless E2E scenario (rule 6). The data (`item_proto`, `mob_proto`, `item_attr`, `dragon_soul_table.txt`, `blend.txt`, quests) is not in the repo.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-66 | Split `GuildWarManager` in smaller parts (declaration, timers, score and ladder). S2-32 is done (PR 17) | gameplay-engineer | S | No behaviour change: the guild war tests and E2E stay green; no class above 400 lines | to do |
| S2-95 | Handing over the ownership of a guild to another member, as an item of its own: today the owner can only disband it (PR 153) | gameplay-engineer | M | The owner hands over to a member of the guild; the old owner keeps a rank; one write unit; tests per refusal (offline member, other guild, a war running); an E2E | to do |
| S2-100 | A `MoveReason` of its own for the mark of the scroll of return, so that the movement log tells it from other moves. It is an addition to the plugin API: an entry in `docs/plugins/API-BREAKS.md` | gameplay-engineer | S | The log of a use of the scroll shows its own reason; the entry is in the page of breaks; the ledger test that reads the source still passes | to do |
| S2-108 | The first arena season: its length and its end, and the start of it: the beta's records go back to zero at the first season (owner, 25/12). The server has a closed state and shows the record while it is closed (PR 341) | game-designer (the owner decides) | S | The length and the end are in `docs/design/arenas.md`, with the settings that carry them; the records of the closed season are at zero when the first one opens; a test of the start and the end of a season with a fake clock | postponed: ranked seasons are an idea of our own, so they wait for the later branch (27/12) |
| S2-111 | Words of the docs that still call item bonuses missing: the pages of the settings and the designs that say a bonus does nothing, now that the bonuses count (PR 333, 334, 345) | gameplay-engineer | S | A search of `docs/` for the old words finds none; each bonus in `docs/design/item-bonuses.md` says what it does today | to do |
| S2-102 | An analyzer that refuses blocking waits in the build, as rule 2 of `CLAUDE.md` asks: `.Wait()`, `Task.WaitAll`, `Task.WaitAny`, `.Result` on `Task<T>` and `ValueTask<T>`, and `GetAwaiter().GetResult()`. Scope: the projects that run on the tick or are called from it (Game.Server, Core, CorePluginAPI); tests and tools are out. The ADR comes first and decides the tool (a new dependency, for example `Microsoft.CodeAnalysis.BannedApiAnalyzers`) and lists the places that may wait (a start, a stop) | tech-lead (with server-core-engineer) | M | An ADR; every such call already on main is either removed or listed in the ADR with its reason; the build fails on a new one in the scope; a CI step builds a scratch file that contains a `.Result` and expects the build to fail | to do |
| S2-104 | The root `.dockerignore` leaves out `appsettings.*.json` (also `appsettings.Production.json`: right when the image takes its configuration only from the environment), `.vs`, `*.user`, `src/Executables/**/data/` and `**/.env`; and the comment of `ShipQuests.targets` names the right path | devops-sre | S | An image built from a folder with those files does not hold them; the image starts with its configuration from the environment only; the comment is right; the image check of the pipeline passes | to do |
| S2-96 | A prize owed while a player is away: the dungeon prize (PR 195) and other debts to a character that has no session, when there is more than one process. ADR first, with the design: a named write of the queue for a character without a session, in one transaction with the session number, so an older session can never take it back | persistence-engineer (with gameplay-engineer) | M | An ADR first; tests on two processes: a prize owed to an offline character is paid once at the next login, never twice and never lost; a write of an older session is still refused | to do: the design stands and is written as an ADR first |
| S2-54 | Hidden and watching players: who sees each of them, what ends the state and what a client never receives (design in `docs/design/visibility.md`, PR 41) | gameplay-engineer | S | The 24 cases of the design as tests | in progress: the hidden player is built (PR 358, 362); the staff member who watches is being built |
| F2-06 | Mount costume: follower mob (proto VALUE1), `/ride` with affects 221 and 533, `MountVnum` in the character packets, spec blocks (OX, arena, polymorph), `/ride` rate limit. Depends on F2-05. Notes from the F2-03 review: the polymorph uses 2·level + 2·ST of the polymorph; mounted, the stats become the horse's when they are higher | gameplay-engineer | M | Byte-by-byte test of `CharacterInfo` with `MountVnum`; E2E scenario: wearing the mount makes the follower appear; `/ride` sends the `MountVnum` to the neighbors and applies the bonuses; removing the item dismounts | to do |
| F2-07 | Dragon Soul stones, base: window 5 (1152 cells with Mythic), decks 0/1 (cells 212–223), qualification (affect 540), activation by `/dragon_soul a` and `/dragon_soul d` (affects 541/542), time on socket 0 spent in the tick, stone bonuses through the F2-02 engine, `ItemUseToItem` CG 0x3C for recharge. Depends on F2-02 | gameplay-engineer | L | Byte-by-byte test of `ItemUseToItem` (7 bytes + sequence) and of `SetItem` with window 5; tests per rule (stone in a slot of the wrong subtype refused, cells 212–223 of window 5 do not count as equipment); E2E scenario: a stone in the activated deck 0 gives the bonus and 60 s later socket 0 went down by 60 | to do |
| F2-08 | Dragon Soul stones, refining: `TPacketCGDragonSoulRefine` CG 0xCD (47 bytes) and `TPacketGCDragonSoulRefine` GC 0xD1 (5 bytes); grade (including Legendary → Mythic), step and strength with the tables of `dragon_soul_table.txt`; distance to the alchemist on each request; extraction. Depends on F2-07 | gameplay-engineer | M | Byte-by-byte tests of both packets and of each reply subtype; tests per rule (repeated cells count once, equipped stone refused, fee only charged with the item created); E2E scenario: two equal stones and the success seed go up one grade; far from the NPC the request is refused | to do |
| F2-09 | Gift (item box): `player_gift` table, protocol through chat commands (`gift_info`, `gift_item`, `/gift_get`, `/gift_refresh`), atomic collection (only delivers if the row was waiting and belongs to the player) | persistence-engineer | M | Format tests of the chat commands; concurrency test: two collections of the same row only deliver one; E2E scenario: a yang row created for the bot shows up in the box and the collection adds the yang | to do |
| F2-10 | Offline shops: `TPacketCGMyShop` CG 0x37 (36 + N × 17), shop items with won (47 bytes), `TPacketGCShopSign` GC 0x27 (38), NPC 30000, `shop_cost`/`shop_limit`, maximum of 40 items and of shops per player, sales to the gift, a single core owning each shop (Redis lock). Depends on Phase 2 item 1 (private shops), F2-09 and F2-12 | gameplay-engineer | L | Byte-by-byte tests of the three packets; tests per rule (41 items refused, repeated cell refused, equipped/locked item refused, price above the maximum refused, won only collected by the owner); E2E scenario: the owner opens the shop with 2 items and leaves, another bot buys 1 and the yang shows up in the owner's box | to do |
| F2-11 | Shop search: CG 0xD8 (64), 0xD9 (1), 0xDA (6) and GC 0xD8 (3 + N × 76), 0xD9 (1); requires the magnifying glass/glass in the inventory, a result limit and a rate limit; the purchase carries the vnum and the price the buyer saw. Depends on F2-10 | gameplay-engineer | M | Byte-by-byte tests of the five packets; tests per rule (search without a magnifying glass refused, results above the cap cut, purchase with a changed price refused); E2E scenario: the bot searches by name, sees the other bot's shop and buys remotely with the glass | to do |
| F2-12 | Won (cheque): `EPoint.CHEQUE = 145` and a column on the player, maximum 999, exchange at the NPC (1 won = 100,000,000 yang; 3 % yang fee when exchanging to won), won on the ground (item 80020), won in trades (subheaders CG 6, GC 8 and 9). Depends on S2-16 and trades (Phase 2 item 1) | gameplay-engineer | M | Byte-by-byte tests of the `CharacterPointChange` of point 145 and of the trade subheaders; tests per rule (maximum checked before debiting, overflow refused); E2E scenario: exchanging 1 won takes 103,000,000 yang and gives 1 won; the dropped won is picked up by another bot | to do |
| F2-14 | Old pet: quest item → follower mob (map on the server), one pet at a time, item bonuses while summoned through the F2-02 engine, disappears if the item leaves the inventory. Reuses the F2-06 follower | gameplay-engineer | M | Tests per rule (second pet refused, dropped item unsummons in the same tick); E2E scenario: using the item makes the pet appear and raises the points; dropping the item removes the pet and restores the points | to do |
| F2-19 | **Low priority.** `ApplyAddon` of items with `sAddonType`: not done because `ItemData` does not read that field (a gap left from F2-17) | gameplay-engineer | S | `ItemData` reads `sAddonType`; an item with an addon receives its bonuses when created, with a table test and a fixed seed | to do |
| F2-20 | **Low priority.** Follow-ups of F2-03: startup warning for protos with element applies above the cap; `GetMobDamageRate` (event rate); the marriage bonus in the attack calculation; the skill element resistance is only wired in `Entity.SkillElementResist` (it is still to be used when there is skill damage on the server) | gameplay-engineer | M | Tests per point: the warning shows up with a proto above the cap; the event rate changes the mobs' damage; the marriage bonus adds up as designed; the resistance enters the skill damage | in progress: `GetMobDamageRate`, the warning for applies above the cap and the `BattleSettings` reload (S1-106) are done. The marriage bonuses came with the lovers' items (PR 426); the element resistance to skills is missing |
| F2-21 | **Low priority.** Costumes: show the message also on move, drop and destroy of the weapon under the costume (today only on equip). Depends on F2-05 | gameplay-engineer | S | Tests: moving, dropping or destroying the weapon under a weapon costume gives the original's message and does not touch the item | to do |
| F2-22 | **Low priority.** Costumes: `TIMER_BASED_ON_WEAR` (DS items only) and a test of the `ItemManager`'s `FrozenDictionary` | gameplay-engineer | S | Tests: an item with `TIMER_BASED_ON_WEAR` only spends time while equipped; the `FrozenDictionary` gives the same protos as before | to do |
| F2-25 | **Medium priority.** Refuse trades and shops with the glasses (shop search) when those systems exist. Depends on trades, private shops and F2-11 | gameplay-engineer | S | Tests per rule when the systems exist | to do |

## Create content

Plan in `docs/design/creating-content.md`. CT-07 and CT-08 are done. Dependencies in parentheses.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| CT-01 | ADR of the content format: packs, inheritance, ranges, version | tech-lead | S | ADR accepted, with the options of section 2.1 of the plan | to do |
| CT-02 | Pack loader: items and monsters with inheritance; drops, groups, shops and spawns read from the pack (depends on CT-01) | gameplay-engineer | M | An inherited test item and monster work in an E2E; without packs, the loaded data is equal to today's | to do |
| CT-03 | Validator: library, command line and a CI step (depends on CT-02) | gameplay-engineer (with devops-sre) | M | A test per error rule of section 3.2; a broken pack turns CI red with the file and the id | to do |
| CT-04 | Safe startup: a content error prevents startup with a clear message (depends on CT-03) | server-core-engineer | S | Test: a missing id in a spawn point gives the file and the line, not a loose exception | to do |
| CT-05 | Pack texts and export to the client, with `format` and version (depends on CT-02) | gameplay-engineer (with protocol-engineer) | S | Export equal byte by byte in two runs; a missing text is an error | to do |
| CT-06 | `/reload_content`, only in `Development` (depends on CT-03) | gameplay-engineer | S | Changes a monster's life without restarting; with an error it changes nothing; in production the command does not exist | to do |
| S2-78 | An idea of our own, off without its file, for later. Rarity label for the items (common, rare, legendary and so on): **data only, given by the realm**. The server reads it from a file of the realm next to the item tables, checks it at the start, and gives it to the wiki export; it changes nothing in combat or drops. The bag sort (S2-67, done in PR 56) may use it as a key, as a step of its own once this one is in | gameplay-engineer | S | A file with labels loads; an unknown item or label stops the start with the name; without the file nothing changes; the wiki export carries the label; a test of the sort by label, if the sort uses it | to do |
| CT-11 | Budget simulator: time to kill, gain per hour, value of the drops (depends on CT-02) | balance-designer | M | Runs over a pack and writes the table of section 5.1; the approved targets stay in the validator as warnings | to do |
| CT-12 | Write `server_attr` from an open format | server-core-engineer | M | Round trip equal cell by cell on a test map | to do |
| DG-03 | Entry and exit: NPC, checks and transport (depends on DG-02 and QM-03). Nothing is charged: the prize is counted. Two conditions: the "one core" check also holds when maps move to other cores later, and the test with the real client (a floor of the same map far away, entering twice a map at the same coordinates, a character warped out dead) comes before the code | gameplay-engineer | M | Entry E2E; each refusal tested without charging | in progress: DG-03a (PR 117), DG-03b (PR 121) and DG-03c, the consent of the party (PR 172), are done; the test with the real client is not in them, so the row stays open until it is confirmed |
| DG-04 | Place, saved position, connection and server drop (depends on DG-03) | persistence-engineer (with gameplay-engineer) | S | E2E: coming back within 3 minutes, coming back late and killing the server | to do |
| DG-08 | Headless client: dialogues, map change and chest; full scenario (depends on DG-05 and QM-11) | protocol-engineer (with qa-automation) | M | The list of section 5.6 runs green | in progress (with QM-11) |
| DG-09 | Load with instances (depends on DG-05) | qa-performance | S | 30 instances with 240 bots within the tick targets; stable memory after 500 openings and closings | to do: 30 copies with 240 players who stand still cost 78 us a tick (PR 173); the limit needs bots that fight |
| DG-11 | Spec, lines and balance of the first dungeon (depends on CT-11) | game-designer (with quest-designer and balance-designer) | S | Spec with numbers and the chosen map; the first dungeon is the classic tower, as in the original game (`docs/design/dungeon-pieces.md`) | in progress: the pieces are designed (PR 425, 429, 430); the numbers belong to the realm's file |
| DG-12 | Pack of the first dungeon (depends on CT-01 to CT-05, CT-07, CT-08 and DG-01 to DG-11) | gameplay-engineer | M | The list of section 5.6 green and 5.8 complete; played by the owner | to do |
| DG-13 | Dungeon on another core: shared group and place in the cache (depends on DG-04). Only if one core is not enough | server-core-engineer | L | E2E with two cores | to do |
| DG-21 | Classic tower: the whole climb with bots, and the load of 30 copies | qa-automation (with qa-performance) | S | Tests 27 and 28 of the page; tick p99 below 20 ms | in progress: the whole tower is climbed by three bots and a probe of 20 runs exists (PR 472); left: the measurement of 30 copies (S2-119) |
| DG-26 | The two group bosses and the seven floors of the Catacomb, each written as a made-up test dungeon file and played whole by bots, and the load measurement of the seven floors (`docs/design/dungeon-pieces.md`, `docs/design/catacomb-pieces.md`) | qa-automation (with qa-performance) | M | An E2E per dungeon from the entry to the prize; the tick of the seven floors in `docs/perf/` | in progress |

## Party finder, arenas and channels

Designs: `docs/design/party-finder.md`, `docs/design/arenas.md`, `docs/design/channels.md`. Each step changes nothing for a player while its feature is off.

The party finder and the ranked arenas are ideas of our own that differ from the classic game: options, off by default, for later.

| ID | What | Owner | Est | Acceptance criterion | Status |
|---|---|---|---|---|---|
| PF-03 | Party finder: the window, with the targets by category and three tabs (parties, drops, my party). Needs PF-02; the window itself is made outside this repository | protocol-engineer | M | Two real clients make a party from different maps and enter; the original client plays a whole session beside them | to do |
| PF-06 | Party finder: attempts and abuse. Needs PF-02; before the feature is turned on. The tick cost is S2-83 | security-engineer (with qa-automation) | M | The table of tests of PF-06 in the design | to do |
| PF-07 | Party finder: the list of the other channels, read from the cache. Needs C3 and C4 | server-core-engineer | M | A listing of channel 2 seen on channel 1 within 10 s; asking answers with the channel to go to; gone 15 s after channel 2 stops | to do |
| AR-08 | Arenas: security review and load. Needs AR-07 | security-engineer (with qa-performance) | S | As in the design | to do |
| C2 | Channels: the manifest and the realm list written from the channel list; the operations guide (with S2-55) | devops-sre | S | As in `docs/design/channels.md` | to do |
| C3 | Channels: the state of each channel in the cache; `/channel N` with the refusals of a travel and a wait | server-core-engineer | M | As in the design | to do |
| C4 | Channels: what is realm-wide and what is not (whispers, guild chat, shout, guild wars, friends) | server-core-engineer | M | As in the design | to do |

## Gaps against the classic game (CG)

What a player of the classic game meets and the server does not have yet, in the order of the first ten hours. The quests of the first levels (QM-04 to QM-10, QC-01 to QC-09) are in their own section and are **P1**. "The realm's data" is what a server brings in its own files.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| CG-02 | **Priority P1.** Items whose use does nothing: potions for attributes, scrolls of return and travel, the item that protects against the loss at death, and the other use subtypes that the count will show. Changing and adding bonuses, the rare bonuses and the refine scrolls work already (`ItemUseToItemHandler`) and are not part of this row. An item with no effect is not spent | gameplay-engineer | L | A table of every use subtype with its effect, made from the count; a used item does its effect and is spent in one write unit, and one that cannot do it is not spent; a test per subtype; a count of how many shop and drop items have a working use | in progress: the potions for a time, the two scrolls (PR 260, 271, 269), worn special items at a death (PR 395, 396, 398), the Zen Bean and the smith's scrolls (PR 436, 439), a use that does nothing says why, the bait, the shop bundle and the Bravery Cape (PR 473, 482, 486, 490), the hair dyes, the Skill Reset Document, the experience fish and the chest keys (PR 495, 501, 507, 510), the classic items of the two special places with no settings, the White Flag, the Book of Forgetfulness and the fireworks (PR 543, 547, 556) are done; left: the Fugitive's Cape, the table of the use subtypes and the rest of `docs/design/items-use.md` |
| CG-09 | **Priority P3, after the classic items.** A later addition to the game (2013), not classic. Belts and the later equipment slots. Today a belt cannot be worn. The classic belt also opens slots of its own in the inventory: if the design keeps that it is closer to L | gameplay-engineer | M, L if the belt has its own bag | The slot and its bonuses exist; a belt is worn, checked by level and type, and its bonuses count; a test per refusal; the slot count is in the character packets only for connections that know it | to do |
| CG-13 | **Priority P3.** Kingdom war: the wars between the kingdoms. Part of the events of the ROADMAP. The quiz event is done in its classic form (PR 481, 485, 494, 497); what comes later for it is CG-24 | gameplay-engineer (with quest-designer) | L | A design page first; then E2E with bots: the war has its rules and its limits tested | in progress: KW-1 to KW-8 are written (PR 512, 516, 519, 522, 523, 530, 531, 534); the war stays off by default, with 66 places a kingdom, until the run with 300 players of section 3 of `docs/design/kingdom-war.md` is done on a quiet machine; not tried with a real client. The quiz event is done in its classic form (PR 481, 485, 494, 497, 502, 503) |
| CG-14 | **Priority P3.** Guild land and buildings: the land, the buildings and what they give. Map objects with their own tables and packets. Needs CG-12. Every piece after the design gets its own row | gameplay-engineer (with persistence-engineer for the tables and protocol-engineer for the packets) | L | A design page first, split in pieces of one pull request each; byte tests of the new packets (rule 4); a migration on the three databases; an E2E where a guild takes land and puts up a building | in progress: parts 1 to 9 of `docs/design/guild-land.md` are built (PR 580, 585, 588, 589, 590, 595, 596, 599, 602, 603); left: a look with a real client |
| CG-16 | **Priority P3.** The fifth class of today's game (Lycan) (`docs/qa/classic-parity.md`) | game-designer (with gameplay-engineer) | L | A design page first, with the owner's yes or no; then an E2E | to do |
| CG-20 | **Priority P3.** The classic dungeons (tower, caves, dragon): the engine exists, not these | quest-designer (with gameplay-engineer) | L | A design page per dungeon; each gets its own row, for the gameplay-engineer; an E2E from the entry to the prize | in progress: the tower is designed (PR 425, 429, 430), its steps are DG-15 to DG-21, of which DG-15 to DG-20 are done and the load of DG-21 is left; the two group bosses are DG-22 and the Devil's Catacomb is DG-24; the caves and the dragon are to do |
| CG-21 | **Priority P3.** The ruler's blessing of a kingdom (+10 % for the attacker's side, -10 % for the victim's). It needs a ruler of a kingdom, which is not built | game-designer (with gameplay-engineer) | M | A design page of the ruler first; then a table test of the +10 % and -10 % after the 90 % rule | to do |
| CG-24 | **Later.** The quiz event: an automatic run by a calendar, and its two options (a level range, one player for each address), off by default (`docs/design/quiz-event.md`) | gameplay-engineer | S | With the options off nothing changes; an E2E of a run started by the calendar, and one for each option | postponed |
| CG-25 | **Priority P2.** The seasonal events of the classic game: for some days the monsters also drop an event item, with what each feast has around it (`docs/design/event-periods.md`) | game-designer (with quest-designer and gameplay-engineer) | L | A design page per feast with its drops, its quest and what the operator writes; each feast played by a headless E2E before, during and after its period; off until the operator names dates | in progress: named periods, their drops, the daily event tied to one, the fireworks and the quests of a period are done (PR 551, 553, 556, 559); left: the feasts themselves |
| CG-26 | **Priority P3.** Guild marks: the small 16x12 picture beside the name, with the connection the client opens for marks, the list, the sheets and the upload. The emblem of CG-14 (part 8) needs it | protocol-engineer (with gameplay-engineer) | M | Byte tests of the packets (rule 4); an E2E where the owner uploads a mark and another player receives it; size and kind of the upload are checked | in progress: the marks, their upload and the emblem are built (PR 600, 601, 602); left: a look with a real client |
| S2-114 | The 12 rules of `docs/qa/classic-parity.md` marked UNKNOWN: a second point spent by one command, immunity to stun and slow, skill power by level, the starting potions, a scroll that keeps the level, the chances of refining, the pages of the bag, monster sight, how long a body stays, the wait to revive, the wait after leaving a guild, members by guild level | qa-automation (with game-designer) | M | Each row has a source and a new state, or says that the server keeps its own choice, with a test that pins it | in progress: the rows have a new state on the parity page (PR 391, 513); left: a test that pins the 5 s a body stays (our choice). Still unknown there, and not part of the 12: horse levels 22 to 30, the biologist's step table and the curse (decided, see Decisions) |

## Quests

From the `quest-designer` (context in `docs/design/quests/`). The IDs `QM-xx` (engine) and `QC-xx` (chain 01) are kept so references in the documents stay right. The full criteria are in `docs/design/quests/items-for-the-producer.md`; the QC items use as criterion the "E2E scenario" of each quest in `chain-01-the-village-bell.md`. QM-01, QM-02 and QM-03 are done.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| QM-07 | **Priority P1.** Arrows and places: `TargetCreate` (GC 125), `TargetUpdate` (GC 123), `TargetDelete` (GC 124) and the "arrived at the place" event in the validated movement | protocol-engineer and gameplay-engineer | M | The `client-engineer` first confirms the size of `TargetUpdate` in the build. Byte tests of the three. E2E: M1's arrow, the bot walks to the point and receives the `TargetDelete` | in progress: the three packets and the arrival at a place are done (PR 292, 308); the end-to-end criterion is still open |
| QC-09 | **Priority P1.** Letters and arrows across the whole chain. Depends on QC-01 to QC-08, QM-06 and QM-07 | gameplay-engineer | S | Each step shows the letter with the right title and counter and the arrow at the NPC of the player's village, on the three maps | in progress: the letters (PR 283, 286), the arrows (292, 308) and the page (309) exist; the chain is not checked end to end |
| QC-10 | **Priority P1.** A limit for each account on the rewards of the first quests (potions and yang), so that characters of one account do not draw them again and again. The numbers come from the balance-designer | balance-designer (with gameplay-engineer) | S | The numbers are in `docs/design/` with the reason; a test: a second character of one account gets the reward only up to the limit, and the first quest is not blocked for a new account; the limit is a setting, off by default (an idea of our own, 27/12) | to do |
| QM-25 | **Priority P3.** VS Code for quest writers: the colours of the language and a task that runs the check, in `tools/vscode-quests` | gameplay-engineer | S | A `.quest` file opens with colours; a fault of the check shows in the list of problems | in review: to be opened in VS Code (built in PR 526: see the colours, and a fault in the Problems list) |

## Balance

From the study by the `balance-designer` (`docs/design/game-loop-and-balance.md`, section 6). Order: BAL-01 → BAL-09 → BAL-07; BAL-04 → BAL-05; BAL-11; BAL-10 before the closed beta; BAL-12 before the open beta.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| BAL-08 | Extract the missing the reference client data to the resources folder (outside the repo): the `shop`, `shop_item`, `refine_proto` and `skill_proto` tables from the MySQL dump (part 002) and the VM server's drop files, if they are filled in there | persistence-engineer | S | Files in the reference server data (kept outside the repository)db/` with a note in the resources `README`; nothing in the repo; the analysis script now reads `refine_proto` and `shop` and the study is updated with the refining and potion costs | to do |
| BAL-12 | Content hole at 70–78 (section 2.2): spiders 2 (mobs of level ~64) are below the player and the Exile Caves 1 (~85) are still 8 or more levels above; the 71–80 range takes 456 h against 110 h at 61–70. A map or a dungeon around level 75 (mobs from 72 to 78), with a spec from the `game-designer` and quests from the `quest-designer` | game-designer (with quest-designer and balance-designer) | M | Spec with map or dungeon, mobs and levels; with the proposed spawns, the script's model gives the 71–80 range at most 1.5 times the hours of the 61–70 range (today 4.1 times) | design done (PR 58); decided (27/12): the demon tower as in the original game; more experience in the red forest is our own idea and waits, off; the build is to do |

## Management API and web interface

The API reads, commands and player accounts are done (ADR-007, parts 1 to 3), and so are rankings, logins and personal data (PR 16). The web interface is one big item, to be detailed when the study arrives.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-47 | **Big item, to be detailed when the study arrives.** A web interface for managing the server. Depends on S2-63 and S2-64 (the logs and the sanctions it needs are done) | tech-lead (with tech-scout and art-director) | L | To be defined after the study: scope, design, authentication and audit | to do |
| S2-63 | Management API, part 4: a read of the item movements (S2-48). Rankings, logins and personal data of an account are done (PR 16). Staff reading the logins and the personal data of an account is done (PR 55) | persistence-engineer | M | Read routes per credential with tests of what each credential may see; nothing that identifies a player is returned to a credential that has no right to it | to do (the movements read) |
| S2-65 | **Low priority.** Password recovery: a request is dropped while the login server does not know the staff list; keep it until the list is back. Codes hashed with a server secret (HMAC) once the configuration has one that fits | persistence-engineer | S | Test: a request made without the list is answered by email after it returns; the codes cannot be recomputed from the database alone | to do |

## Postponed

Postponed by ADR-005: the new negotiated cipher took their place.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-12 | Cipher spike (ADR-002): the 14 algorithms in CTR in .NET (BouncyCastle or other) give the same bytes as Crypto++; confirm MARS and the Crypto++ default parameters (RC5 rounds, TEA variant) | protocol-engineer | S | Test per algorithm with known vectors; list of what is missing | postponed (ADR-005): the new cipher (S2-27) goes first |
| S2-13 | Option B of ADR-002: 0xFB/0xFA key exchange and per-connection cipher on the server and in the headless client, switched on by configuration (including the Pong with a sequence byte when the cipher is on); mandatory in production before the open beta. Depends on S0-12 and S2-12 | protocol-engineer | L | Test with the VM vectors; E2E scenario of encrypted login; benchmark with no regression > 5 % | postponed (ADR-005): the new cipher (S2-27) goes first |

## Notes for a release, and gates

### Next server version: from PR 495, 500 to 504, 506 to 520, 522 to 557, 559 to 571, 573 to 586, 588 to 590, 592, 595, 596, 600 to 603 and 605

**Breaking changes** (details in `docs/plugins/API-BREAKS.md`)

- `horse_tests.json` is no longer read: the horse's levels are the script `quests/horse_training.quest`, which the realm writes (`docs/docs/Guides/horse-training.md`). The server does not start while the old file is there without that script. `Game:Horse:MedalItem` is gone, and so are the `horse.train.*` texts (PR 509).
- `biologist.json` is no longer read: he is the script `quests/biologist.quest` (`docs/docs/Guides/biologist.md`), and its bonuses must be allowed in `Game:Quests:Limits:LastingBonuses`. The server does not start while the old file is there without that script (PR 514).
- `Game:Skills:SoulStoneId` is no longer read: the item is named in `quests/shipped/soul_stone.quest`; a realm with another number copies the file to `quests/` and changes it. The `quests.soul-stone-*` texts stand there too (PR 518).
- A quest in JSON is no longer read: a realm that still has a `.quest.json` does not start, and the start names each file and the part of the guide that says how to convert it (`--check-quests` says the same). Saved steps and counts go on (PR 524).
- An option that the server does not know, without a section, now stops the start, with the list of the ones there are (PR 529).
- A quest of the realm that breaks a rule of prizes stops the start, with the reason (`--check-quests` says the same; a shipped one is left out with a warning): what a shop pays for the items of a `repeats` payment is at most what that payment takes, for `daily` it counts against `MaxYangDaily`; a `daily` or `repeats` quest may not have a `tradeable` drop that a shop buys or that the Alchemist takes; no quest may drop what a craft of the realm or another quest takes (PR 539, 542, 544).
- `round_at` is now a reserved word in quest scripts (PR 559). PR 557 to 565 do not change the plugin API.
- Plugin API: `IGuildExperienceManager.GetMaxPlayers` is gone, and a plugin that replaces the guild experience table implements `ILoadable` too (PR 577). A donation of experience no longer goes through `IGuildManager.AddExperienceAsync`, so a plugin that wraps it is not called for a player's donation (PR 581). `IGuildManager.TryDisbandGuildAsync` takes the character who disbands, and `IsLeaderAsync` is gone (PR 583). `IDungeonGuards` has a new member, `Takes` (PR 576).
- In a dungeon file, `maxAlive` of waves with `around` now counts only the living helpers: a file that raised it to leave room for the rest lowers it (PR 582).
- For client authors: the time packet now carries the date, in seconds since 1970, and not the server's uptime in milliseconds. A client that read it as uptime has to change with the server; no error shows the difference (PR 605).
- For plugins and code: the types of the Biologist and the quest classes `GrandMasterQuest`, `TestQuest` and `LevelUpQuest` are gone, with their texts. `CorePluginAPI` is untouched.
- Saved progress of the three quests goes on.

**For who runs a realm**

- Run `drop_tables.py` again for the new drop tables. Ordinary monsters no longer give skill books or soul stones (PR 511).
- New: `Game:Quests:Places` (PR 500), `Game:Rates:TimedExpBonusCap` (PR 507). The kingdom war is written (`Game:KingdomWar`, `docs/design/kingdom-war.md`) and off by default: keep it off until the run with 300 players is done. It has been seen only by headless tests, not with a real client (PR 516, 519, 522, 523, 530, 531, 534).
- New words in the quest language: places and what is done in the saddle, `repeats`, the hand-over of a thing, lasting bonuses, `steps` for events that several steps share, `on use` for a quest of an item (PR 500, 509, 514, 517, 518); items that may be traded from a drop (`tradeable`) and the bonus `resist_hits` (PR 532).
- A treasure chest gives what the realm's data says; without its group it says that it has no effect, and stays (PR 510).
- A spawn line keeps as many monsters or groups alive as its count says, so lines with a count above 1 spawn more than before. A line with a time of 0 never appears, and the start warns for each map (PR 520).
- For quest writers: `--play-quest <file>` plays a script in the terminal, with no client, server or database (`--data` was not tried with a whole realm); `tools/vscode-quests` has colours and a check task for VS Code, not opened in VS Code yet (PR 525, 526, 529).
- A connection with too many packets that fail or are refused is closed: `Hosting:PacketLimits:FaultsPerWindow` (100) within `FaultWindowSeconds` (10), 0 is off; `FaultBrakeAddresses` (10) stops the closing when connections from more addresses than that would be closed, and logs one error. Metrics `FaultCloses` and `FaultsBraked` (the connections that the brake left open) (PR 541, 546).
- A realm with empty `HalfLossItems` or `GuardItems`, or an empty list of the special kinds, now has the classic items: rings of experience, thief's gloves, the leader's book, the Goddess Tear and Lucy's Ring work when worn. `Game:Special:ClassicItems` `false` turns the classic lists off; a list of your own counts either way (PR 543, 547).
- New: `Game:Periods` (named periods and what monsters drop during them; none by default) (PR 551); `Game:Logout:Seconds` and `FightSeconds`, 3 and 10 by default, 0 is no wait (PR 554); `Game:Special:Fireworks` (the classic seven when empty) and `FireworkWaitMs` (PR 556).
- New in the quest language: quests that come by themselves, a hunt for each level and prizes drawn in a range (PR 545).
- Quests of a season: a script names a period of `Game:Periods:Dates` and never holds a date, so the same quest comes back every year. `--check-quests --config` reads your periods, and the server warns when its clock jumps by a minute or more (PR 559).
- A dungeon can ask at its entry for a thing (`entry.takes`), a wait (`entry.everyHours`) or a finished quest (`entry.needsQuest`); bosses can be helped by stones and eggs (`bossAids`); monsters can get up again (`rises`); going on can cost a thing (`goOn.takes`); a boss can have moves and bands of its life (PR 557, 560, 563, 564). No dungeon that ships uses these yet.
- A quest step can talk with a dungeon's guard, and the entrance stays open beside it (PR 562). A quest can begin with using an item, such as a book (PR 561).
- A number in a spawn or group file that the monsters' table lacks no longer stops the start: the start names it and leaves it out (PR 565).
- Guild levels need the table of guild experience in the data folder, which is now read at the start; without it the log warns and no guild goes up a level. The second column of `exp_guild.csv` is not read any more (PR 577). `Game:Guild:DonationCommandSeconds` (1) is the time between two donations of one player (PR 578).
- Guild land is on when the data folder has `lands.json` (`docs/docs/Configuration/guild-land.md`); without the file nothing changes. It has a migration, `AddGuildLands`. Not tried with a client, nor with two game servers side by side (PR 580).
- More for dungeon files: life back in a fight, strength by how many stand, stones drawn at each return, a dungeon's own win time and monster limit, a wait that is the leader's, a place shut after an entry, a wait from leaving, gates, helpers round a boss, one-way doors, an open first floor, monsters in a rest and round the true stone, a drawn place, and up to 1,500 monsters at once in a copy (60 by default) (PR 567, 570, 571, 576, 582). No dungeon that ships uses these.
- `Game:Dungeons:MaxMonstersOfCopies` (6,000) limits the dungeon monsters of the whole server; a dungeon file whose own number passes it stops the start (PR 586).
- Guild land: buildings need `buildings.json`, whose optional `walls` say which pieces block the way. `Game:GuildLand:MaxDecorations` (60) is the most stones and trees on a plot; `Game:GuildLand:IdleDays` (90, 0 is never) is how many days of the realm's running time with no login a Guild keeps its plot. `Game:Guild:MaxMoney` (2,000,000,000) is the most a Guild keeps, and `MoneyWarningYang` (100,000,000, 0 is off) tells the staff when much is taken in a day. Migrations for `GuildBuildings`, `GuildMoneyMoves`, `AddGuildLandCountedDay` and `AddGuildAltarStep` (PR 588, 589, 590, 595).
- Guild smiths and the alchemist are buildings of `buildings.json` with an `npc`; `ownChance` and `otherChance` in `mining.json` (60 and 30) are the chances of a smelting, and `Game:GuildLand:AlchemistChangeYang` (3,000,000) is what the owner pays to change the alchemist's ore (PR 596, 603).
- Guild marks and emblems have the migrations `AddGuildMarks` and `AddGuildSymbols`. The character list is no longer written in debug logs (PR 600, 601, 602).

**What players notice**

- Hair dyes and the bleach work; a new dye is possible 3 levels after the last one (PR 495).
- The Skill Reset Document sets one class skill back to 0 and returns up to 17 points, after two questions (PR 501).
- The grilled Sweetfish and Goldfish give more experience for 30 minutes; timed experience bonuses give +100 % together at most (PR 507).
- A treasure chest opens with its key, dragged onto it (PR 510).
- Books, soul stones, scrolls and materials fall from other monsters than before; a soul stone comes every 6.7 hours (PR 511).
- The horse's training, the Biologist and the Soul Stone talk in quest windows. A ride begins on the map of the places of the player's own kingdom. The Biologist takes one piece a day (PR 509, 514, 518).
- Logging out dead counts as reviving on the spot: the same chance of losing experience, and the next login where the player fell, after what is left of the wait (PR 515).
- A quiz ends at a restart and sends everybody home; a winner with a full bag can get the prize from the staff again; the walk to the stands is spread over several ticks (PR 502, 503).
- A dungeon floor no longer keeps places for monsters that left it alive (PR 508).
- When staff run it: the kingdom war, with sign-up, access grounds, a key and a gate for each kingdom, two rounds, a last boss and a bonus for the winners (PR 519, 522, 523, 530, 531, 534).
- The arena's ranking is up to date after a match (PR 528).
- An area skill with an item on the ground among the monsters hits them all; an item on the ground cannot be chosen, clicked, attacked or given to (PR 533, 535).
- Log out, change of character and quit now wait 3 seconds, 10 in a fight (PR 554).
- The quick bar keeps all four pages, a thing stands on it once, and a refused change is put right on the screen (PR 546, 550, 555). Not tried with a real client.
- The White Flag hides its user for a while, the Book of Forgetfulness takes back one skill point, and the fireworks can be set off (PR 547, 556). Not tried with a real client.
- A wedding gift waits for a busy guest; the wedding and quiz halls have the persons of their map, and the quiz hall refuses a person's shop and teleporter (PR 540, 548, 549).
- A fighter who is out of a kingdom war is no longer a victim of it (PR 536).
- Who reaches the quiz after the entry closes arrives in the stands; the server's own talks have button texts; the line of the travel wait says that the player has just arrived (PR 548).
- Quests of a season are offered while their feast is on (PR 559).
- A dungeon can ask for a thing, a wait or a quest before the entry and says which is missing; an entry that fails no longer starts the full wait (PR 557, 560, 564).
- In dungeons: bosses helped by stones and eggs, monsters that get up again, a thing asked to go on, and bosses with moves (PR 557, 563, 564).
- Missions can begin with a book. A hunt that must be done alone counts for who did most of the damage (PR 561).
- A mission book gives one hunt drawn from a list, with a prize that shows when it is paid; the hunt can be given up (PR 568). Not tried with a real client.
- A dungeon's guard first says what the player lacks himself (PR 566). In dungeons, the clock also says when 10 and 5 minutes are left (PR 576).
- A guild holds 32 members at level 1 and 2 more for each level, and can go up levels (PR 577). A donation of experience is taken and credited together (PR 581).
- Only the owner disbands a guild, makes generals and changes ranks and their rights; news is deleted by its author or the owner (PR 583).
- A guild can buy a plot of land from the Land Agent, where the realm has plots (PR 580).
- The owner of a Guild builds on its plot, where the realm has `buildings.json`. Not tried with a real client (PR 585).
- Any member puts money into the Guild and only the owner takes it out (PR 588). The owner can pull a building down, with nothing back, and walls block the way (PR 589). A Guild that nobody enters for 90 days of the realm's running time loses its plot and keeps its money (PR 590). The altar of power adds 6, 12 or 18 members (PR 595).
- The Portuguese texts say "dungeon" everywhere (PR 592).
- A guild has its own smiths and an alchemist on its plot, with a lower fee for its members (PR 596, 603). Not tried with a real client.
- A guild can have a mark beside its members' names, from level 3, and an emblem on its plot (PR 600, 601, 602). Not tried with a real client.

### What changes for who updates a realm

- **Before you update:** account names and account e-mails are now unique ignoring case. If two accounts differ only in case, the server does not start (the login server, also in `Single`): it lists the account ids and changes nothing. Decide which account keeps the name or e-mail, then start again (PR 415, 418).

- `Game:Skills` is a new section: `CastWindowMs` (3500 ms by default) is the time in which the hits of a skill count, an optional file `skill_motions.csv` gives each skill its own, and `Leaps` says which skills put their user behind the victim and how far (PR 277, 287).
- `Game:Battle:SpeedHackLimitBonus` is gone. A settings file that still has it starts, and the value is ignored. `Game:Battle:HitBudgetSwings` and `HitBudgetMarginPercent` are new: the pace of plain hits and shots is a budget of swings (PR 315). `Game:Battle:MinAttackIntervalMs` is the pace of the monsters' blows (PR 281).
- Bow skills do damage again: every projectile of a skill hurts, and the target named just before its use is kept (PR 298, 313).
- The first, the seventh and the daily quest are files in `content/quests/` (in JSON then; scripts, `<id>.quest`, today: PR 524); a realm's file replaces the shipped one, and `--check-quests` checks them (PR 302, 317).

- A realm does not start when no spawn point of a dungeon's entry map puts the dungeon's guard there (PR 320). A map without any spawn data is not judged, and `--check-dungeons` does not see this one, because it runs without a world. A dungeon file without a name reads as its id made readable.
- A shot at a target past the reach and margin of the shot has no target and does nothing; before, it counted towards closing the connection (PR 322).
- New settings: `Game:Dungeons:PhaseWorkPercent` (1), `PhaseActs` (5) and `MaxLivePerAddress` (10); `Game:Battle:Aggro:WanderRadius` (1500); `Game:Data:NameEncoding` (`windows-1252`); in a dungeon's file, `experienceOverLimitPercent` (25 when not named, 100 before) (PR 357, 359, 363, 364, 365).
- Spirit recovery by class slows hunting: it is meant to reach a server together with the classic respawn (`docs/design/classic-pace-2.md`), so a server is not updated from `main` with one and without the other. The classic respawn clock is now on by default (PR 452).
- Defaults that change: `PrivateShops:RequiredItem` 0 to 50200 (the bundle must be on sale in a general store, or nobody can open a shop), `PrivateShops:MinLevel` 15 to 0, `PrivateShops:SafeZoneOnly` true to false, `Death:SharePercent` 3 to 0 (bands by level), `Pvp:ProtectBelowLevel` 30 to 15; new `Storage:OpenFee` (500), `Restart:AutoTownSeconds` (180), `PrivateShops:BodyArmourOff` (true), `Pvp:ForeignMapDamagePercent` (90), `Battle:StealOneIn` (10), `Restart:EntryProtectSeconds` (5), `Storage:ReopenSeconds` (10) (the 10 minutes of a duel challenge are fixed, not a setting), and 20 small red potions in the starting kit, bound to the character (PR 379, 381, 386).
- New settings that are off (PR 384): `Drops:NothingWithoutExperience` (false).
- Migrations: `AddStorageFeePaid` (existing storages count as paid, PR 379) and `AddItemBound` (one column, false for the items that exist, PR 386). Going back from PR 386 does not keep the potions bound.
- Enchanted Blade buffs saved before the update keep the old rule until they run out, some minutes (PR 383).
- `Game:Battle:Aggro:WanderRadius` 0 also turns off the monsters' way home: a monster led away stays where it was left.
- Migrations: `UniqueAccountNames`, `UniqueAccountEmails` (PR 415, 418), `AddGuildSkills` (an existing guild starts with full spirit and no skill, PR 400) and `AddMarriages` (PR 416).
- On by default: `Game:Death:Items`, a death with a negative rank from level 50 leaves items on the ground (PR 411); `Game:Drops:RankBonus`, more drops with a positive rank (PR 395); the party's bonus of 5 % after 60 minutes together (PR 394).
- Off until the operator brings its data: `fishing.json`, `mining.json`, `biologist.json`, and the Old Lady, guardian and ring of marriage (PR 399, 401, 408, 409, 416).
- The worn special items are one list, `Game:Special:Kinds`, which replaces the item numbers that were options of their own; the gloves double the drop chance once and no longer change the dice (PR 396, 398).
- Plugin breaks of PR 391 to 411 are in `docs/plugins/API-BREAKS.md`; among them `IPartyManager.SetAttacker` is now `SetRole`.
- On by default: monsters' plain hits slow, poison, stun, hit critically, and pierce as the monster table says (`Game:Battle:MonsterEffectChancePercent`), with a protection of ours, also on: a rest of 3 s between stuns (`MonsterStunRestSeconds`) (PR 423).
- Monsters come back on the classic clock by default; `Game:Respawn:Classic` `false` returns to groups that come back when all of them are dead (PR 452). `MaxLeaderlessGroups` is 0 by default.
- Berserk and Fear now act on plain hits and arrows (`Game:Battle:BerserkDamageTakenPercent`, `FearPercent`; 0 turns one off) (PR 438).
- Quests 1 to 4 are scripts (`.quest`) now: a realm with its own files for them checks them with `--check-quests` (PR 428, 444, 455).
- A bad line in `refine_scrolls.txt` stops the start and is named (PR 439). Without `alchemist.json` there is no Alchemist (PR 437).
- Migration `AddMarriageFightDay` (PR 426). New entries in `docs/plugins/API-BREAKS.md`.
- Hitting a monster with SP drain costs the player SP; the drain by the monster's own hit is off (`Game:Battle:MonsterSpDrainPercent` 0) (PR 469).
- On by default: `Game:MonsterSkills`, with rows for the classic bosses (`FirstUseMinSeconds` and `FirstUseMaxSeconds` are gone), and monsters that call helpers, up to `Game:Battle:MonsterHelpersPerFight` (10) in a fight (PR 476, 491).
- Six numbers of the horse's first test leave `Game:Horse` and stand in `content/quests/horse.quest`; an old key is ignored with a warning (PR 496).
- Replace an installed updater before a release with a manifest over 4 MiB goes out (PR 499, ADR-006).
- Migration `AddMarriageRefunds` (PR 451). The quiz is off until `Game:Quiz:Enabled` (PR 481).

### What players notice

- A refused "Accept" of a quest says why: the quest's own line about the level, or that it is not offered any more (PR 319).
- The finder's chat line for a dungeon is in each player's language, and a dungeon without a name shows its id made readable (PR 320).
- The arena's window has the player's page (points, rank, place, matches, wins, losses, draws, how busy each queue is, the hours) and the rankings of a mode and level range, 15 rows a frame (notice kinds 6 and 7, PR 325). What the server does not keep yet goes as "none": the season and days left, streaks, last matches, class and guild in the rows. A client that did not ask for notices gets the chat lines as before.
- The second, third and fifth quest are files (PR 323, 336), with the same lines and rewards; a finished second quest says nothing more at the armour seller.
- Every arrow of the double shot lands (PR 324, 340) and shares the damage of one hit; the number of arrows is the skill's own, 2 + floor(6k), 15 at most; a critical is rolled for each arrow.
- The finder tells the leader and the asker at once when a request comes, is taken back, lapses, is accepted or is refused (`PartyFinderMine` with request 0, at most one packet a player every 250 ms).
- The strengthening skills give what their table says: six gave nothing and three gave half (PR 342). A word of the table that the server does not know gives one warning at the start.
- The thrown skills of every class hit again (PR 332); they were broken by the change of PR 322.
- Vitality and intelligence count (PR 333). Regeneration, double experience and fall resistance count (PR 334). All the bonuses of a plain hit count, in the order of `docs/design/item-bonuses.md` (PR 345).
- The cure and the buffs count the weapon's magic value (PR 335). Stealth works and ends with the player's own blow (PR 342).
- A rider is where he is seen: the time of a step counts the saddle's speed (PR 343).
- No duel begins in a safe zone, and the player reads why (PR 339).
- In the arena: streaks, the last matches, and class and guild in the ranking (PR 331); the record while the season is closed (341); a second stun lasts half as long and a third does nothing (347); the right final score at the end of a match (330).
- Party members out of sight are told to a client that asked for notices, for its minimap (PR 329).
- Quests 1 to 7 are files, and a bot plays them in a row on the three first maps in every pipeline (PR 344).
- A hidden player is seen only by himself and his party, and is seen again when a hit lands on him; he cannot trade or open a shop, and is told why (PR 358, 362).
- A poisoned, stunned or slowed monster is seen to be so, and a dead player who comes into view lies dead (PR 353, 356).
- Life and spirit begin to recover when the bar drops (PR 360).
- A refusal on the first page of an offer ends the talk, and the menu of a person with several events ends with Close (PR 354, 355).
- Dungeons: taking part asks for a share of the life and a number of acts, the members appear a step apart, a win after the day's prizes gives 25 % of the experience, a boss grows with the party where its file says so, monsters stroll near their place, and the closed door says where the guard is (PR 357, 359, 363, 365, 366, 368).
- Item names keep their accents, the party list tells a member who is elsewhere or away as such, and numbers have separators (PR 364).
- Dungeons and movement: a character faces the floor he enters, figures look the way they stand, a stone calls at tenths of the life it has, and the ambush is judged from where the two stand (PR 371, 372, 374, 375, 376).
- Classic rules: support skill points and defence follow the level; a shop takes a bundle and opens on any open map; the first storage opening costs yang; the dead are restarted in town after a time; experience lost at death goes by level; duels and entry protection; the starting potions are bound (PR 378, 379, 381, 382, 386).
- Combat: recovery by what the player does and by class, poison leaves 1 life, steal on one hit in ten, the lengths of stun and slow, a slow in the arena with diminishing length, and the damage on another kingdom's map (PR 383).
- Monsters: they give up a chase and walk back; experience, items and alignment go by damage, as in the classic (PR 384).
- New: fishing, mining, guild skills, the horse's name, levels 2 to 21 and riding skills, the Biologist, party roles and calling a member, marriage, the two special equipment places (PR 394, 396, 399 to 402, 406, 408, 409, 412, 416).
- A death with a negative rank can cost items (PR 411); no trade opens right after a hit (PR 417); a monster whose data gives it no sight never attacks first (PR 391).
- A server download that is ready to use, with a `create-account` command (PR 410).
- Players around see an emote, and kiss and slap ask the other first (PR 427); a rider arrives in the saddle after a warp, and a horse ride stays on the player's map (PR 424).
- Love points and the lovers' items, books of Leadership and Combo, the Combo switch, the Alchemist, the Zen Bean and the scrolls of the smith (PR 426, 431, 436, 437, 439, 447).
- Dungeons: the true stone among false ones, a phase with a clock, monsters that come back, keys and seals (PR 433, 435, 445).
- Closing a question with Esc is a plain no (PR 432); a quest player has room for 1,024 flags (PR 440).
- The wedding, its guests and its music; potion brewing, ore in jewellery, the energy crystal; the quiz led by the staff (PR 451, 454, 457, 462, 463, 471, 475, 497).
- Monsters: states when short of life, a death blow, boss skills, standing up again and helpers (PR 460, 476, 483, 491).
- Dungeons: a smith, a floor where the players say when to go on, a first floor shared by everybody, and horses (PR 448, 453, 458, 484, 492).

### The server's own choices

Where the public sources give no number, the server chose its own. Each is an option of `Game:Battle`, except the two durations and the shot time, which are in `Game:Skills` (`docs/docs/Configuration/game.md`).

| Option | Default | What it sets |
|---|---|---|
| `RegenBonusScalePercent` | 100 | how much of a regeneration bonus of the items counts |
| `ExpDoubleFactor` | 2 | how many times the experience a lucky kill gives |
| `ManaBurnPercent` | 100 | the share of the damage taken from the victim's SP when the bonus fires |
| `KillRecoverPercent` | 10 | the share of the maximum that a kill gives back |
| `HitSpRecover` | 5 | the SP that comes back when a hit lands on the wearer |
| `ReflectPercent` | 100 | the share of the damage of a reflected hit |
| `BonusStunSeconds` (`Game:Skills`) | 2 | how long a stun of the items lasts |
| `BonusSlowSeconds` (`Game:Skills`) | 4 | how long a slow of the items lasts |
| `ShotPassMs` (`Game:Skills`) | 175 | the time between two arrows of the double shot |

### Migration and plugin breaks

- Migration `AddPlayerScoreEntries` (SQLite, MySQL, PostgreSQL): the table of the last matches of a player and list. Going down drops it (PR 331).
- Plugin breaks, in `docs/plugins/API-BREAKS.md`: `IScores` has two new members and `ScoreChange` two new optional ones (PR 331); `GameEventManager` is an instance, no longer static (PR 338).

### Before the next client version goes to players

- The client must have the window of the skill path: a server with PR 314 sends a client that asked for notices no dialog, only the notice.
- The client must have the duel and arena buttons (notices of PR 304 and 312).
- The client must handle what is new: the fishing packet, the dig motion and the guild skills (PR 399, 400, 401), checked with a real client.
- What nobody has seen on a screen yet: S0-13.
- One run of a real client at the highest attack speed of each class, on foot and riding, with `HitBudgetDryInLastMinute` at 0.

### Before a realm opens

- The example deletion code of the account guide must be changed.

### Still owed

- QM-06: the headless client's `ClickLetterAsync` (left from QM-11) is in no merged pull request.
- QM-07: the end-to-end criterion.
- The measurements on a quiet machine: S2-119.
- The `AwayQuestsBenchmark` pair (0 against 5) from a quiet run.
- S2-101 (the teleport scroll) is closed without being built: no item asks for it. A new row if one is ever added.

## Decisions

- No limits on the summed bonuses in combat: the better equipment wins (owner's decision; the proposal, PR 37, was closed).
- Defaults follow the original game; ideas of our own are options, off by default, and wait for a later branch (owner, 27/12).
- The rest of 3 s between monsters' stuns is a protection of ours and stays on by default, so that a group of monsters cannot hold a player for ever (27/12).
- A monster's curse has no effect: decided on 27 Dec 2026 under the owner's rule that defaults follow the classic game. The public page on status changes (https://de-wiki.metin2.gameforge.com/index.php/Statusveränderung) lists slow, poison, bleeding, stun and burning, and no curse; so the field of the data stays without an effect until a public source says otherwise.
- A map of a dungeon is not opened as a field: the Devil's Catacomb and the Red Dragon Fortress wait for the dungeon work.
- `SecureRandom` stays in production; the injected `Random` (S1-81, S1-98) serves the tests.
- The game stays as close as possible to the original (the owner's decision). In F2-03, element and race bonuses follow the original's formula (element only).
- Game locale in Portuguese (PT-PT, but with the term "Guild"; `MONETARY_UNIT2` becomes "Cem Milhões") and English; everything else in the project is in English.
- Hidden player (owner, 25/12): a hit that lands shows him again; his party sees him; no trade, shop or drop while hidden; still allowed in the arena for now.
- Dungeons (owner, 25/12): after the day's prizes, a win gives 25 % of the experience.
- Regeneration (owner, 25/12): the clock of life and spirit starts when the bar drops.
- Arena (owner, 25/12): the beta's records go back to zero at the first season (S2-108).
- The item shop sells looks only (the owner): no attack or defence percents from it.
- S1-84: `MaxConnectionsPerIp` configurable, 5 by default, 0 turns it off.
- A PR that breaks the plugin API adds an entry to `docs/plugins/API-BREAKS.md` (rule in `CLAUDE.md`).

## Later (to be specified)

- GM panel and audit logs (Phase 3), on top of the management API.
- Table-based fidelity tests of the formulas (damage, critical, stat limits, with values from the original behavior).
- `.claude` skills for the agents (`add-packet`, `add-command`, `add-quest`).
- Small, pre-existing: `Warp` saves the position before sending the packet; `GetPoint` without a `LogWarning` per unimplemented point; a test that pins `Inventory.Size == CLIENT_EQUIPMENT_START`; validate `Position` in `GuildRankChange`; `NpcTranslationManager` loaded at startup; warning when `AdvertisedIpAddress` is invalid; party invites without self-invite or spam.

## Done in this repository

Pull request numbers are the ones of this repository. Items still open after their pull request keep their row above.

| ID | What | PR |
|---|---|---|
| S2-18 | Every packet the client can send in the game is read; friends, storage, private shops and shop search first answered "not available yet" | 1 |
| S2-19 | Quest packets read (with S2-18) | 1 |
| S2-20 | Sash, shop search and alchemy packets read (with S2-18) | 1 |
| S2-61 | Friends list, with requests, blocks and who is online on every core | 3 |
| S2-60 | Storage of the account, with a password: put, take, move, split and join | 7 |
| S2-62 | Private shops: up to 40 items from the bag, each sale one write unit for both players | 10 |
| S2-53 | Duels by `/pvp`: the other must be in view, can refuse, and the challenge lapses | 6 |
| S2-56 | Migrations tested on a real MySQL and PostgreSQL in CI, also from the previous release | 13 |
| S2-42 | What was left of the trades between players | 27 |
| S2-43 | One function for use on an item and refine | 26 |
| S2-37 | Dodge and block, and the effect of critical and penetrating hits (with part of BAL-13) | 23 |
| BAL-01 | Experience rates by level range, then items and yang, from configuration | 8, 22 |
| BAL-04 | Experience of a kill: level difference, cap per kill and status points as in the balance study | 18 |
| BAL-05 | Experience and drops follow the damage done; the party shares the experience of a kill | 12, 20 |
| BAL-10 | An experience table of our own for 99 levels; the server starts with it built in | 21, 25 |
| BAL-11 | The cap of the sash, from configuration | 8 |
| (guild) | Players found and disband guilds at the village guard | 5 |
| (guild) | Guild changes reach members on other game processes; empty guilds cleaned | 15 |
| (items) | Stacks of items join and split, with a line in the item history | 9 |
| (items) | An error in the middle of a use or a refine writes nothing; one rule for a commit whose outcome is not known | 14, 19 |
| (docs) | Behaviour described in our own words; the rule of the party's attack bonus; agent files describe only the server | 11, 29, 2 |
| (ci) | The game server Docker image starts again, and CI starts it on every change | 33 |
| (tests) | Folder email sender writes whole files in order; flood tests, last-packets tests and a quest dialogue without text fixed or made steady; a wrong `exp.csv` stops the start | 4, 24, 28, 36 |
| S2-51 | Every message to the player in Portuguese and English, one file per feature, with a test that refuses text outside them | 32 |
| BAL-07 | Counters of the yang and items created and destroyed, by reason | 34 |
| S2-32 | Guild wars like the original; refusing guild invites during war and the invite block | 17 |
| S2-67 | `/sort_bag` puts the bag in order and joins stacks | 56 |
| S2-72 | Party roles: the leader gives the attacker role, one change a second | 45, 54 |
| BAL-13 | The party's attack bonus, from the leader's leadership | 45, 54 |
| DG-01 | The engine for dungeons: copies of a map, entering, leaving, saving, the steps DG-02 to DG-07 (`docs/design/instances.md`) | 63 |
| DG-02 | Map instances: a monster enters the map it was made for; copies of a map with their own monsters and players, closed when idle (`Game:Dungeons:*`) | 89, 98 |
| S2-64 | Real deletion of accounts when the 30 days of a requested deletion are over, with no row that identifies the account | 44 |
| (drops) | Drop tables for levels 1 to 40, written by a script from the design document (BAL-09, first part) | 48 |
| (yang) | Yang from the item tables follows the yang rate; one limit for the yang a character holds | 50, 52 |
| (market) | Where a private shop may open: the first of four parts of the player market | 42 |
| (design) | Hidden and watching players, and who shares the experience of a party; what to do from level 70 to 78 and the first dungeon | 41, 58 |
| (management) | Banned accounts are not in the rankings; login records finished at the stop | 51, 30 |
| (tools) | The data of a server for a wiki, and the grades of the spirit stones; the wiki export knows the folder in any case | 31, 46 |
| (fixes) | Storage refuses two items in one cell; a list in the configuration replaces its default; the block on duels ends with the session; six guild packets send their size | 38, 39, 35, 43 |
| (fixes) | The save queue stops with a time of its own; a refused guild founding frees the name at once; an expired mail code is not sent; a limit starts over when its time ends | 59, 60, 61, 64 |
| (login) | Back in at the first try after a lost connection (the old session is closed and saved); no entry stays for an address that waits no more | 62, 80 |
| (items) | Boxes with prizes, read from `special_item_group.txt` (`docs/design/item-boxes.md`); small follow-ups of the boxes, the roles and the yang | 71, 79 |
| BAL-14 | Resistance to penetrating hits on normal hits; combat bonuses have no limit (owner decision) | 72 |
| (core) | Two processes cannot share a core id (first part of S2-55) | 67 |
| (logs) | Log files are rotated and deleted (30 days, 200 files at most) | 73 |
| (persistence) | Old movement and staff command lines can be deleted after a time the operator chooses (first part of S2-57) | 74 |
| (fixes) | Motion files separated by tabs are read right | 70 |
| (tests) | Two waits of the session tests do not fail now and then; the stop test of the save queue has its own time limit | 69, 77 |
| (tests) | The tests of the counters run alone | 65 |
| (management) | Staff can read the logins and the personal data of an account (S2-63, first part) | 55 |
| (tests) | Allocation tests with one measure and a spoiled count that no longer breaks them; a second login waits for the first session to end | 49, 57, 47 |
| (management) | Management API, part 4 (first parts): staff reading the logins and the personal data; personal data only with the password | 55, 76 |
| (market) | Player market, part 2 (S2-74): sell from any map, listings and the box | 82 |
| (guild) | Expel a member and leave the guild; ranks from the guild window, one guild command every 2 seconds | 81, 99 |
| (features) | One entry point per feature and the events the core raises (ADR-008); a failing listener is left out and no event is dropped; what should be a feature (plan) | 83, 95, 96 |
| (daily-event) | The daily event, the first feature: more drops at the hours of a calendar, off by default; a day's limit for `/event` | 102, 112 |
| (items) | A refused box takes back only what it added; a box is held before its prizes are placed; chances of a box with decimals | 91, 104, 92 |
| (combat) | Resistances to a type of weapon count on normal hits | 107 |
| (monsters) | Each monster hits at the pace of its own attack animation (`Game:Battle:MobAttackSpeed`), part of CT-10 | 110 |
| (world) | Monsters and metins are born on free ground (S2-73, first part) | 100 |
| (persistence) | Retention and log settings checked at the start; an upper limit for the retention of movements (S2-57, part) | 88, 106 |
| (tools) | The wiki export can bring the areas of the monsters, off by default, rounded to cells, bosses left out | 97 |
| (design) | How high the bonuses can go; the arenas and their defaults | 87, 103, 111 |
| (management) | What changed for the sites that use the API | 85 |
| (fixes) | The staff log keeps its last lines and the stop time is checked | 78 |
| (tests) | A block, dodge and resistance of 100 pinned; an erased account probe with POST; the close of a client that does not read; two undos of a box one at a time; a trade failure explains itself | 93, 94, 84, 113, 114 |
| S2-73 | Monsters and metins are born on free ground; the members of a group that find no ground are tried again, and the new metric `SpawnPointsWithoutGround` | 100, 109 |
| (management) | An erased name leaves the staff logs, and a late cancel is refused (S2-64 follow-up) | 90 |
| (persistence) | See when the save queue falls behind: metrics, a warning and the age in the health | 105 |
| (monsters) | Monsters recover life out of combat, off by default (CT-10 part) | 108 |
| (items) | Boxes and quest rewards share one unit (`GrantAsync`) | 101 |
| DG-03a | The place of a character in a copy of a map | 117 |
| (tests) | A free port needs at least two tries | 116 |
| (tools) | The wiki export leaves the bosses out of the spots; says how fast, how far and from where a monster fights; says whether monsters recover | 115, 123, 143 |
| (combat) | A player's resistance never raises the damage; a boss casts its skill with a warning, off by default (S2-76 part); a boss's blow can throw the players back, off by default | 119, 120, 126 |
| (drops) | The drop table script writes all or nothing and checks the shops | 122 |
| (points) | A hit on a player sends only its life (`CharacterPointChange`, 0x11, 17 bytes) | 124 |
| (world) | The town points are read in the order of the file | 125 |
| (tests) | The characters of the places test have their row | 128 |
| (market) | Buying, taking back and collecting the yang (ME3); the market is still off | 129 |
| (player) | The life and the SP are kept with the character | 130 |
| AR-01 | One place that says why a player cannot do something now (`WhyNot`), and one question for what a player may start now | 131, 141 |
| C1a | The channels of a server are configured (`Game:Channels`, `Hosting:ChannelId`) | 132 |
| (movement) | A knockback keeps the movement budget; the server decides where a knockback ends | 133, 135 |
| (spawn) | Monsters come back sooner where few of them stand, off by default (`Game:Respawn`) | 134 |
| (fixes) | A hit never takes the life below 0; the distance between two points is worked out in double | 137, 138 |
| AR-04 | Numbers of a feature for each character (`PlayerScores`, `IScores`) | 139 |
| (protocol) | The guild news packet writes what it reads, and the sizes of the guild packets | 142 |
| PF-04 | One place for the chance of a drop (`DropChances`) | 144 |
| S2-80 | A benchmark run on demand for a branch or a pull request against main | 162, 164, 177 |
| S2-81 | Kills with drop tables in `KillBenchmark` | 151 |
| S2-83 | Tick cost measured: the party finder with 1,000 listings and 200 windows costs 8.4 us a tick | 173 |
| S2-68 | Only who takes part shares the experience of a kill | 171 |
| S2-74 | Player market, steps ME2 to ME5: listings, buying, limits and the packets of the window, search and prices. The market stays off until S2-90 | 82, 129, 155, 176 |
| S2-79 | Market limits, review and hold by the staff, sellers under a sanction (ME4) | 155 |
| S2-84 | Rules of the restart: a wait after the death, a rule by place, the war's restart with full life and SP. Known limit: who logs out dead skips a wait longer than a login | 168 |
| CT-09 | Portals between the maps and inside them | 127 |
| PF-01 | Party finder: listings and asks, limits and ends, the bosses of the maps as targets, off by default | 150, 159 |
| PF-02 | Party finder: the packets 0xE8 to 0xEC | 159 |
| AR-03 | Arenas: the rounds of a match | 161 |
| AR-05 | Arenas: the contract (`IArenaMatches`, `MatchEnded`) | 163 |
| AR-06 | Arenas: the queue, off by default | 163 |
| C1b | Channels: busy and full states, a place kept for who loses the connection, the last place taken in one step | 152, 158 |
| S2-82 | A ranking is not ready until the sanctions service has answered once | 157 |
| DG-03b | A party enters its own copy of a map and leaves it, off by default | 121 |
| DG-03c | Each member of the party says yes before the entry | 172 |
| (dungeons) | Nobody comes into the game on the base map of a dungeon | 170 |
| (channels) | A failed claim of a map is tried again; a second channel needs a cache that can claim | 140 |
| (fixes) | Ask again after a wait in the founding of a guild and in the storage; a limit to the scores changed in one call | 146, 147 |
| (teleporter) | An NPC takes a player to another map, from files, with the price shown being the price charged | 156, 160 |
| (guild) | The owner is told to disband the guild instead of handing it over; the ranks of a new guild are in the founder's language | 153 |
| (maps) | Maps that are not open yet (`Game:Maps:Closed`) | 174 |
| (protocol) | The packets of newer clients in one table; who gets `AttackBroadcast` (S2-36, part) | 166 |
| (release) | The files of a release in blocks by content, covered by the signed manifest (ADR-009; S2-93, part) | 183 |
| (ci) | Every action by commit and Dependabot; 25 minutes for the tests | 167, 175 |
| (fixes) | The server listens once the tick runs; a chat change that arrives while the value is read is not lost | 179, 181 |
| (tests) | The test server returns when the tick runs; the caller of the market search is a thread of its own | 178, 184 |
| (docs) | What the party finder and the copies of dungeons cost a tick | 173 |
| S2-85 | Every move made by the server (entry into a copy, a login elsewhere, a restart) places the player through one method and resets the movement check; the client is told when the entry puts a player elsewhere | 194, 206 |
| S2-86 | Saves of an older session move nothing, proved on one core and on two; every write names its session, with no default | 193, 199, 200 |
| S2-87 | The session lasts as long as its connection; guards of its renewal; both keys in one step; a login does not wait for a game process that is gone | 182, 192, 202 |
| S2-92 | `Game.Tests` in a job of its own | 203 |
| S2-88 | A level sends the points once | 204 |
| S2-89 | The newest refresh of a member's guild wins | 201 |
| DG-05 | The phases of a dungeon, from its file: floors, waves, a limit on deaths | 169 |
| DG-06 | Bosses that call help below a share of their life | 169 |
| DG-07 | The prize of a won dungeon, once for each character and day, with a day that changes at 06:00 | 195 |
| (market) | Several buyers, a stop in a purchase and eight flows on three databases; what to check before turning the market on; its database calls leave the tick (S2-90, part) | 196, 197, 207 |
| (perf) | A crowd in one view as a benchmark; the view after a move no longer grows with the square of the crowd; a kill sends the experience, not all the points | 186, 187, 188 |
| (release) | The steps of an updater, safe against cuts and a hostile file server; its phases, and what a folder holds without a network (S2-93, part) | 189, 198 |
| (yang) | A reason in the ledger for the teleporter's price and the guild's fee; closed maps for the staff | 205 |
| (tools) | The drop tables read spawn lines with spaces, as the server does | 208 |
| (texts) | The Portuguese texts say Guild | 191 |
| S2-94 | The guards of a dungeon ask the travel rules twice: a test for a refusal that shows only at the second check | 180 |
| S2-98 | The view of a walker by distance, not on every tick: 240 who walk at one spot among 1,800 monsters cost 31.5 ms a tick before, measured against main | 211 |
| DG-14 | The name and the lines of a dungeon in both languages, and a metin stone's call within the limits | 210 |
| AR-02 | Arenas: the rules of a match, and the matches fought in a copy of the arena's map | 154, 180 |
| AR-07 | Arenas: points (Elo), four lists and ranks | 213 |
| QM-11 | Headless client for quests: read and answer dialogues (`QuestPage`, `ReadQuestAsync`, `AnswerQuestAsync`, `ContinueQuestAsync`, `WaitUntilAsync`) | 215 |
| (dungeons) | Two limits of open copies, a copy where nobody acts closes, the experience after the day's limit, a prize that cannot be claimed is tried three times | 214 |
| (market) | The sanctions call leaves the tick; a probe of the collector (S2-90, part) | 212 |
| S2-91 | A monster chooses its target as in the classic game (weights per player; no 10 % rule) | 185 |
| AR-09 | The faults of the arena found in a trial: a new round starts in the right place, who won is told, the opponents are shown again to the client | 220 |
| QM-04 | Quest events per player, with a condition (`RegisterEvent`: kill, login, logout, level up, use, equip, shop purchase, skill up, end of a duel, joining a party) | 223 |
| QM-10 | The texts of the quests in files, one file per quest with both languages (`content/quests/<id>.json`) | 227 |
| (dungeons) | The places of the monsters of a dungeon are checked at the start; the monsters of a wave and those a boss calls are marked as called | 216, 228 |
| (texts) | An array of arguments is never one argument; the note on taking part waits its time | 217 |
| (design) | The horse (CG-05): its design, its numbers, and the Power Wave correction | 219, 222, 224 |
| S1-145 | A moment without monsters after a restart on the spot (`Game:Restart:ProtectSeconds`, 5, 0 turns it off) | 251 |
| S2-99 | A kill in a party, and the attacker's bonus, without lookups: each player keeps the entities of his party's members | 246, 263 |
| CG-01 | PvP modes: peace, revenge, free and guild by `/pkmode`, protected below level 30, the mark of the murderer for 30 seconds | 225 |
| CG-03 | Loss of experience at a death by a monster (1 in 3, 3 % of the level, with the exceptions of the design) | 226 |
| QM-05 | Drops that only fall for a quest (`Quest.RegisterDrop`) | 230 |
| QC-01 | The first quest, Newcomer (the Captain 20355, the Guard, ten wild dogs) | 229 |
| QC-02 | The second quest, Well equipped | 258 |
| QC-03 | The third quest, Two paths | 259 |
| (quests) | The realm's texts lie over the shipped ones, line by line; the item of a quest drop is checked at the start; both kinds of a monster count (`Game:Quests:SameMonster`); the check of the texts is `Game:Quests:RefuseBadTexts` | 241, 242, 247, 254, 265 |
| (horse) | The state of the horse (CG-05, 2a); the speed in the saddle (2b); what a rider cannot do; the ticket at the Stable Boy | 238, 244, 261, 270 |
| (items) | Potions for a time and the scroll to the village; the client is told the number of the point of an effect; the flags of an item count when it is dropped; books can be read at the last level | 260, 271, 235, 256 |
| (characters) | A new character starts with the first weapon and armour of his class (`Game:NewCharacter`); the attack value and the names of the NPCs' buttons | 240, 250 |
| (design) | The first hour of a new character | 243 |
| (tick) | What the tick starts comes back to the tick after an `await`; a warp waits for every handler that still runs; a handler that still runs keeps the player's services | 245, 257, 252 |
| (persistence) | The MySQL version is asked once; two buyers at once do not end in a deadlock; a guild unit is tried again when the database refuses it for a moment | 233, 249, 248, 255 |
| (plan) | Why there is no pool of database contexts (ADR-003) | 253 |
| (social) | The block boxes are asked, and the life of others is the real one | 262 |
| (fixes) | A packet with a nested class is written within its size; every text file is UTF-8 in the pipeline; the arena's memory has bounds | 237, 236, 221 |
| (tests) | The first walk after a warp waits for the server's own words; the two that wait for one read in the arena go on one after the other; an evening's rate for the market | 232, 266, 234 |
| S2-103 | Posted work has its share of a tick, and what fails is logged | 276 |
| S2-105 | The magic blows of monsters do damage (`docs/design/monster-magic-blows.md`) | 278 |
| S2-106 | The hits of a skill count while its motion lasts (`Game:Skills:CastWindowMs`, the optional `skill_motions.csv`); a bow skill keeps the target the client names; every projectile of a skill hurts | 277, 313, 298 |
| CG-15 | The seal calls the horse, and it follows its owner | 279 |
| PF-05 | Party finder: the drops of a boss and of a dungeon | 165, 311 |
| QM-06 | The quest page shows what is left (`QuestInfo`); a click on a quest says what to do now | 283, 286 |
| QM-08 | Quest timers and the daily reset (`Game:Quests:DailyResetTime`, `DailyResetZone`) | 288 |
| QM-09 | Flags of the server (`ServerFlags`, table `GameFlags`, `/eventflag`) | 290 |
| QC-04 | The fourth quest, The cracked clapper | 264 |
| QC-05 | The fifth quest, The fallen stone | 268 |
| QC-06 | The sixth quest, The Captain's Trial (a duel against another account, twenty grey wolves) | 280 |
| QC-07 | The seventh quest, The Bell Rings (the bell counts for the kingdom), as a file | 291, 317 |
| QC-08 | The daily patrol, as a file | 317 |
| (quests) | The quests from files: the design (ADR-010), the shared checks of files, the engine `FileQuest` with `--check-quests`, what the page learned, the first, the seventh and the daily quest as files, an offered quest asks | 295, 296, 300, 302, 317 |
| (quests) | The Guard says when to drink a potion; the key, a name and a direction in the first quests; the arrow comes after a login; the page of a quest for the client's own window (0xEE) and the steps for clients that ask (0xED); an empty window | 282, 285, 308, 309, 294, 316 |
| (quests) | A released server has its quests | 272 |
| (items) | The scroll of return; a character keeps its slot and its look; a stack is handed over in one go; the stat commands count the player's own points | 269, 267, 298, 275 |
| (combat) | The classic pace of the monsters' blows; the pace of plain hits and shots is a budget of swings; one question for a player who cannot act; the ninja is put behind the victim | 281, 315, 306, 287 |
| (horse) | The fight in the saddle; the hired horse keeps its time; hunger, food and the revival; the first horse from the stable quest; a called horse's step carries the wrapping time | 273, 284, 293, 297, 305 |
| (polymorph) | The balls of monsters turn their user into the monster; the form of a monster that shoots can shoot | 289, 303 |
| (dungeons) | A check for dungeon files with all faults at once, and dungeons that can be switched off; the client is told which dungeon and floor (notice kind 4) | 301, 310 |
| (protocol) | One frame for notices (0xEF) and duels through it; the arena's state for the client (kind 3); the skill path chosen in a window (kind 2) | 304, 312, 314 |
| (party finder) | Dungeons in the party finder, with their drops | 311 |
| (tests) | The PostgreSQL of the tests takes 500 connections; the erasure's own loop does not run beside its tests | 299, 307 |
| (quests) | What a quest hands over and its counter are one write unit; a refused "Accept" says why | 319 |
| (dungeons) | A dungeon file without a name reads as its id made readable; the start stops when no spawn point puts the guard on the entry map | 320 |
| (combat) | The naming of a shot's target asks what the shot asks, with a budget of namings | 322 |
| (arena) | The player's page and the rankings for the arena's window (notice kinds 6 and 7) | 325 |
| S2-107 | The second, third and fifth quests as files (steps `partyKill`, `buy`, `equip`, `choose`, `skillUp`); a test for each plays it on from every state that the class saved | 323, 336 |
| (party finder) | The finder tells the leader and the asker at once | 321 |
| (skills) | Every arrow of the double shot lands, shares the damage and has time to land; the thrown skills of every class hit again; the strengthening skills give what their table says; heals and buffs count the weapon's magic value | 324, 340, 332, 342, 335 |
| (items) | Vitality and intelligence bonuses; regeneration, double experience and fall resistance; the bonuses of a plain hit; what each bonus does today (`docs/design/item-bonuses.md`) | 333, 334, 345, 328 |
| (arena) | Streaks, last matches, class and guild in the rankings; the record while the season is closed; a second stun lasts half; the final score | 331, 341, 347, 330 |
| (movement) | A rider's step takes the time of the saddle | 343 |
| (pvp) | No duel begins in a safe zone | 339 |
| (party) | Party members out of sight, for the minimap (notice kind 5) | 329 |
| (quests) | Quests 1 to 7 played in a row by a bot on three maps; the count of a hand-over; who has spent the point of the quest already is told that it counts | 344, 350 |
| (refactor) | The shared clicks on a person belong to one server (`GameEventManager`); a stone made by a command calls its monsters | 338, 349 |
| (tests) | A guard in a group or a collection is on its map; two tests that depended on time; the regeneration test does not judge the background saves; steadier allocation counts and ports | 326, 337, 346, 348 |
| F2-18 | Rest of F2-02, part 2: item bonuses and the four stats from items; tests that they go with the item and that `/stat` counts the player's own points | 333, 334, 345, 352 |
| S2-109 | The hidden player: seen by himself and his party, seen again when a hit lands on him, no trade or shop; an area skill finds him | 358, 362 |
| DG-10 | Security review of the dungeons and its corrections: what counts as taking part in a phase, copies per address, less experience after the day's prizes | 357, 359 |
| (dungeons) | What a whole run showed: acts in a phase, places at entry and floors, words, a shared day count; a boss that grows with the party and strolls with a limit; the closed door says where the guard is | 363, 365, 366, 368 |
| (world) | A poisoned, stunned or slowed monster is seen to be so; a dead player who comes into view is told as dead; life and spirit recover from when the bar drops | 353, 356, 360 |
| (quests) | A refusal on the first page of an offer ends the talk; the menu of a person with several events ends with Close | 354, 355 |
| (texts) | Accents in item names, the party list of members elsewhere, separators in numbers (`Game:Data:NameEncoding`) | 364 |
| (server) | The collector's threads are not tied to the cores; the party's places are measured without strolling monsters | 361, 367 |
| S2-110 | A slow in an arena match has diminishing length, inside 10 s (proposal in `docs/design/arenas.md`, built) | 370, 383 |
| S2-112 | A stone calls its monsters at tenths of the life it really has, and the limit of monsters holds while it calls | 370, 371, 373 |
| S2-113 | A character is sent with the way he looks, and faces the floor he enters | 372 |
| (world) | The direction of every accepted movement is kept; a figure set to look south looks south; the ambush is judged from where the two stand | 374, 375, 376 |
| (classic) | The parity page and its tests; support points and defence follow the level; shop bundle, storage fee, starting potions, town restart, death bands, duels, entry protection; the client is told the storage fee | 377, 378, 379, 381, 382 |
| (classic) | The design of the classic pace; recovery, status effects, steal and hit order; chase, rewards and the respawn clock (off) | 380, 383, 384 |
| (items) | Items bound to a character, used for the starting potions; item data cannot use the server's own apply types | 386, 387 |
| (tests) | Test players have a row, so the write queue does not retry | 385 |
| (tests) | The property test of persistence checks that its database is clean between samples | 388 |
| (fixes) | Texts and a stuck question found by a played trial; ending a dialog keeps the question its script asks next; a line above the buttons of an NPC with several events; the count of a hand-over goes back only when the write is not done | 390, 393, 403, 414 |
| (classic) | The magic stone, and the open rules of guilds and monsters | 391 |
| (items) | The client is told what an item refuses | 392 |
| CG-19 | Party: the six roles, the time bonus, calling a member, no leaving inside a dungeon | 394 |
| CG-17, CG-18 | The horse's armour and stats, drops by rank, half the loss at a death | 395, 396 |
| (items) | The two special equipment places and what the worn special items do | 396, 398 |
| (perf) | An empty map costs almost nothing | 397 |
| CG-06 | Fishing: rod, bait and catch; the Book, the Marble and the campfire | 399, 402 |
| CG-12 | Guild skills, points and spirit | 400, 405 |
| CG-07 | Mining: veins, the dig, the pickaxe and the smelting | 401 |
| CG-05 | The horse: levels 2 to 21, its name, the riding manual and the riding skills, the points on getting on and off (with PR 238 to 305; levels 22 to 30 are a proposal, not built) | 404, 406, 408, 412 |
| CG-08 | Polymorph balls; a mounted player cannot take a form | 289, 303 |
| (tests) | The party's links after a change of map; the container helper says why a container did not start | 407, 413 |
| CG-11 | The Biologist, driven by the operator's file (no table ships) | 409 |
| (release) | A server download that is ready to use | 410 |
| CG-04 | A death with a negative rank leaves items on the ground | 411 |
| (accounts) | Account names and e-mails are unique ignoring case in the database | 415, 418 |
| (trade) | No trade opens right after a hit; a death draws from what was offered | 417 |
| (tests) | A refused read of the riding manual keeps the skip-wait affect | 420 |
| (marriage) | Follow-ups of CG-10: pair operations finish before a session ends, ring checks, option checks, the Marble saved with its item | 419, 422 |
| (monsters) | Monsters' plain hits apply what the monster table gives | 423 |
| (horse) | Rides stay on the player's map, a hunt survives a map change, a rider arrives in the saddle | 424 |
| (social) | Emotes are seen by the players around, and an emote for two is asked first | 427 |
| (design) | The pieces of a tower of many floors | 425, 429, 430 |
| CG-10 | Love points and the lovers' items (the wedding is not in it) | 426 |
| QM-20 | The written quest language: talk and hunts, then bring, drops, prizes by class, wrapping texts, map, has, buy and wear | 428, 444, 449, 455 |
| (skills) | Books of Leadership and Combo; the Combo switch; Berserk and Fear act on the hits | 431, 438, 447 |
| (fixes) | Esc on a question is a plain no; the shortcut bar takes only what exists; a quest and the one it replaces save together; the file of the horse's levels waits for the monster table (that file is gone since PR 509) | 432, 441, 442, 461 |
| DG-15, DG-16, DG-17 | The true stone and the clock, monsters that come back, keys and seals | 433, 435, 445 |
| (items) | The Zen Bean; refine scrolls that add to the smith's chance | 436, 439 |
| AL-1 | The Alchemist breaks old equipment into energy fragments | 437 |
| QM-22 | Room for 1,024 quest flags, and a save reads only what it writes | 440 |
| (tests) | Party call tests wait for the question; CI waits longer for a busy database; the parity page keeps no totals | 443, 446, 450 |
| S2-118 | The classic respawn is on by default, and a benchmark of its ceiling | 452, 456 |
| CG-10 | The wedding, what the client is told of a marriage, guests, music, night and snow | 451, 457, 471, 475, 478 |
| DG-18, DG-19, DG-20 | The rest floor, the smith, the shared first floor (everybody may go up) | 448, 453, 458, 492 |
| (dungeons) | Horses in a dungeon; a whole tower climbed by bots | 472, 484 |
| F2-13, AL-2 | The energy crystal | 454 |
| CG-22, CG-23 | Potion brewing; refined ore in jewellery and the Mining Guide | 462, 463 |
| S2-11, S2-76 | Skills of the monsters, on by default, with the classic bosses (measured with #491) | 476 |
| CT-10 | Monsters: regeneration, attack speed, the states, skills and abilities the data has; the curse stays without an effect until a public source says otherwise (see Decisions), and the data keeps the field (states, skills and helpers measured together in #491: +2.4 % median over 24 rounds) | 108, 110, 134, 281, 423, 460, 469, 476, 483, 491 |
| (monsters) | States short of life and the death blow; the drain of SP; standing up again and the reviver; helpers | 460, 469, 483, 491 |
| (quiz) | The quiz event in its classic form: files, entry, questions, judging, prize and end | 481, 485, 494, 497 |
| (quests) | Quests 5 to 7, the daily one and the horse's first test as scripts; hand-over on a talk; words for moments, taking, time and chance; a guide for writers | 459, 465, 470, 474, 477, 480, 487, 488, 489, 496 |
| (items) | A drag that does nothing says why; the bait by double-click; the shop bundle opens the window; the Bravery Cape | 473, 482, 486, 490 |
| (release) | A manifest of up to 16 MiB | 499 |
| (tests) | The memory of the tests; the log of failed tests only; the ceiling benchmark; fixes of tests that failed at times | 464, 466, 468, 479, 493, 498 |
| (items) | The hair dyes and the bleach, the Skill Reset Document, the experience fish with the limit of the timed bonuses, treasure chests and their keys | 495, 501, 507, 510 |
| (quiz, persistence) | The quiz after a restart and a prize that did not fit, the walk to the stands over several ticks, no lag when nothing waits | 502, 503, 504, 506 |
| QM-21 | Every player quest is a script: places and the saddle, the horse's training, the Biologist, the Soul Stone; events shared by several steps | 428, 444, 455, 459, 470, 496, 500, 509, 514, 517, 518 |
| (dungeons) | A monster that leaves a dungeon alive leaves the count of the living | 508 |
| BAL-09 | Our own drop tables, to level 99: books, stones, scrolls and materials from the monsters the wikis name | 48, 53, 511 |
| CG-13 (design, KW-1) | The design of the kingdom war; the operator's file, its checks and the settings, off | 512, 516 |
| S2-121 | The parity page drops what is built and answers its open rows | 513 |
| S2-97 | Logging out dead counts as reviving on the spot, with the wait kept | 515 |
| S2-124 | A spawn line keeps as many alive as its count | 520 |
| CG-13 (KW-2 to KW-7, and the run of KW-8) | The call and sign-up, the access grounds, key and gates, the Holy Land, two rounds, the last boss and the bonus, off by default; the load run is written | 519, 522, 523, 530, 531, 534 |
| QM-23 | A quest in JSON is no longer read; the start names the files that are left | 524 |
| QM-24 | `--play-quest`: a quest played in the terminal | 525 |
| (quests) | A misspelt option starts no server; follow-ups to the quest tools; tradeable drops, the bonus against hits, what falls in `--play-quest` | 529, 532 |
| S2-123 | The tests read on the tick what the tick changes, and a Debug build refuses a read of the bag from outside it. The acceptance was narrowed to the reads that walk a list or a sum; single stored values and polls that retry stay as they are, because they cannot tear or are asked again (decided by the coordinator on 27 Dec 2026; PR 527 was reviewed in that form) | 527 |
| (arena) | The ranking after a match | 528 |
| (world) | A thing on the ground is no target of a skill or a hit, and is not chosen, clicked or given to | 533, 535 |
| S2-117 | Closed as not reproduced: 58 green runs of `DungeonRunTests` after the memory of the tests was fixed (PR 464); two more cases of a run have a test | 538 |
| (kingdom war, marriage) | Who is out of a war is no victim; the wedding gift waits for a busy guest | 536, 540 |
| (quests) | The rules of prizes and of drops; quests that come by themselves and a hunt for each level; the prize of a hunt paid once | 539, 542, 544, 545, 552 |
| (network) | A limit on the failed and refused packets of a connection, with its brake and metrics | 541, 546 |
| (items) | The classic items of the special places with no settings and their switch, the White Flag, the Book of Forgetfulness, the fireworks | 543, 547, 556 |
| (quick bar) | Four pages, a thing once, an answer to a refused change | 546, 550, 555 |
| (halls) | Talk menus with button texts, the persons of the wedding and quiz halls, what the quiz hall refuses | 548, 549 |
| (events) | Named periods and their drops | 551, 553 |
| (session) | A wait before log out, change of character and quit | 554 |
| QM-26 | Quests of a named period | 559 |
| DG-23 | A dungeon can ask for a finished quest before the entry | 560 |
| DG-25 | A boss with moves and bands of its life | 564 |
| (dungeons) | A quest step that asks for the guard has the click | 562 |
| (spawns) | A number the monsters' table lacks is named and left out, and the start goes on | 565 |
| (CI) | The E2E tests run as two jobs beside the others: a round takes about 13 minutes instead of 20 to 24 | 569 |
| QM-27 | Mission books: a used item starts a quest, the book is its cost, the hunt is drawn from a list, it can be given up, the prize is drawn by its parts; the check says when the item has a second source | 561, 568, 573 |
| CG-14 (design, part 1) | The design of Guild land and buildings; a Guild buys a plot from the Land Agent | 575, 580 |
| (guilds) | The member limit follows the Guild's level; a pace for donating experience, whose charge and credit are written together; rights come from the owner and the rank | 577, 578, 579, 581, 583 |
| (tests) | The write of a dig is held in its test until the change is made | 584 |
| (performance) | Measured again after PR 574: the kills of PR 561 and 568 are within 5 %, and every upper bound of the movement of PR 571 is under 5 %. PR 589, the next to touch movement, measured `Walk(10)` again: +0.32 % [-1.10, +2.25] | 574, 589 |
| (guilds) | Guild money; buildings on a plot, pulled down and walked round; a plot lost after 90 days of the realm's running time with no login; the altar of power | 585, 588, 589, 590, 595 |
| (dungeons) | A limit of dungeon monsters for the whole server | 586 |
| S2-126 | The Portuguese player texts say "dungeon", not "masmorra" | 592 |
| (performance) | The cost of the lovers' items and of the quest drops, measured and written down; two more benchmark cases | 593, 594 |
| (persistence) | `add-migration.ps1` writes a migration again | 591 |
| DG-22 | The pieces for the two short group bosses; the guard says first what the player lacks. The two dungeon files belong to each server's content, not to this repository; the whole runs on test files are DG-26 | 557, 560, 566, 567, 570 |
| DG-24 | The pieces for the Devil's Catacomb, M1 to M12 and the clock lines. The dungeon file, and its load measurement, belong to each server's content, not to this repository; the whole run on a test file and its load are DG-26 | 563, 571, 576, 582 |
| (performance) | The cost of a hit with the lovers' items and of the drops of script quests, measured | 598 |
| (tests) | Four allocation counts keep the garbage collector out | 604 |
| S2-71 | A test refuses options bound without `BindOptions` | 607 |

Open pull requests on 28 December 2026: PR 606 (S2-122) and 608 (S2-70).

## Done before the move

Everything below was finished and merged in the old repository, [1stc1t1z3n/quantum-core-x](https://github.com/1stc1t1z3n/quantum-core-x). The old table has the row of each ID.

- **Build, tests and tools (S0):** the merge with the upstream project, CI, the headless client library, the E2E project with an isolated host, the load test tool and its baseline, the security E2E matrix.
- **Simulation model (S1, ADR-001):** the tick on its own thread, the per-connection input queue, one thread for the world state, no I/O in the tick, a configurable tick rate (`Game:TickRate`), the timer fallback.
- **Persistence (S1, ADR-003, ADR-004):** the write-behind queue, one write unit per change, the single session per account, items held while a write is in flight, the item and yang movement log in the same unit (S2-48), the GM command log (S2-49), and account sanctions (S2-50).
- **Network and protocol (S1, S2):** packet limits, the phase filter, reading with one buffer per connection, batched sending, dispatch without reflection, `Pallasite.Protocol` as a separate library, the minimum client version, the negotiated cipher (ECDH P-256 + AES-GCM, off by default) and the signed manifest (server side).
- **Security (S1, S2):** the login attempt limit, chat and command flood limits (commands have their own limit), attack validation (range, speed, cadence), the sensitive-buffer clearing, account delete codes, the staff accounts list.
- **Combat and skills:** attack, support and charge skills, party buffs and heals, duels, the original's damage rules (BAL-02, BAL-03, BAL-06), dodge and status counting per entity.
- **Items:** sockets and bonuses, the equipment bonus engine, element bonuses, sash and costumes, metin stones, healing potions (CT-08), trades between players (S2-38), item upgrading at the blacksmith or with a scroll (S2-39), target info.
- **Monsters and world:** sleeping monsters, the VID dictionary, aggressive monster sight, spawn groups drawn as in the original (CT-07).
- **Quests:** the persistent quest state with an all-or-nothing reward (QM-03), packet strings in CP1252 (QM-01), robust dialogue (QM-02).
- **Management API (ADR-007, parts 1 to 3):** reads, signed commands with receipts and the player account with proofs checked by the login server.
- **Languages:** the account language (pt/en), `/language`, compile-checked texts; the moving of the messages is S2-51.
- **Documentation:** all of it in English; ADR-001 to ADR-007.
