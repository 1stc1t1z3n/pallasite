# Backlog

This is the backlog of Pallasite, a Metin2 server in C# / .NET. It lists what is still to do. What was finished in this repository is a table with its pull request numbers ("Done in this repository"); what was finished before the move is a short summary at the end ("Done before the move"), with a link to the old public repository, [1stc1t1z3n/quantum-core-x](https://github.com/1stc1t1z3n/quantum-core-x). The IDs (S0, S1, S2, F2, CT, DG, QM, QC, BAL, AR) are kept, so every reference in the documents still holds.

Statuses: `to do` · `in progress` · `in review` · `done` · `postponed`. Estimate: XS (under 2 h), S (up to 1 day), M (2–3 days), L (1 week).

Code PRs do not touch this file: the owner says the item and its status in the PR description. The `producer` updates the statuses in a batch, in a `docs/...` PR, after the merges, checked against `gh pr list` (done = PR merged into `main`; in review = PR open). See `CLAUDE.md`, "Workflow". Priority order, from the tech lead: stability > security > performance > features.

## Next two weeks (server)

Goal: finish what is in review, then open the way for the first quests and the first dungeon, and make the drops and the party rules that players will notice on the first day. Stability comes first in each week. Sizes as in the tables below.

| # | Items | Owner | Why |
|---|---|---|---|
| 1 | Review and merge what is open: PR 32 (S2-51 texts), PR 17 (S2-32 guild wars), PR 34 (BAL-07 economy counters), PR 37 (BAL-14), PR 38 (storage: two items in one cell), PR 39 (lists in configuration), PR 35, PR 30 and PR 31 | code-reviewer, security-engineer, tech-lead | Stability first: nine open PRs are the biggest risk of drift. Several later items wait for them (S2-52, S2-66, S2-71) |
| 2 | S2-44: the teleport test that failed once | qa-automation | A failure that nobody has explained |
| 3 | S2-70 and S2-71: the auth image in the CI check, and the test that refuses a plain `BindConfiguration` | devops-sre, qa-automation | Two cheap guards against what PR 33 and PR 39 had to fix by hand |
| 4 | QM-04, QM-10 and QM-11, then QC-01 (with S2-52) | gameplay-engineer, protocol-engineer | The quest state is saved, so events, texts and the headless client are what is left before the first chain can be played |
| 5 | CT-01 and DG-01: the ADRs of the content format and of the instances | tech-lead | Cheap now; every dungeon and content item after them waits for these two decisions |
| 6 | BAL-09: the unfinished drop tables | balance-designer, gameplay-engineer | Only 86 of 5,811 items can be got in a known way today; players meet this at once |
| 7 | S2-72 and S2-68: party roles, and the rule against parked party accounts | gameplay-engineer, game-designer | The party shares experience now; this is what makes it fair, and BAL-13 waits for the roles |
| 8 | S2-67: sort the bag | gameplay-engineer | Small; the client already has the button |
| 9 | F2-06: mount costume | gameplay-engineer | Players expect to ride; one of the smaller items with a visible result |
| 10 | S2-57 and S2-55: retention of `Movements`, and the operations guide | persistence-engineer, devops-sre | Before real players: how much the log grows, and how many processes a channel may be |

Not in the ten, but near: S2-59 (load test on a quiet machine, with the owner), S2-63 (read of item movements), S2-66 (after PR 17 merges).

### For the owner to decide

- BAL-15: the limits on the summed bonuses in fights between players (waiting for the owner's decision).
- S2-54: what a hidden or GM-invisible player is.
- S2-68: the exact rule for who shares experience in a party.
- S2-11 / CT-10: when the option for monster skills may be turned on (it changes combat).
- S1-07: keep or drop the proposal to the upstream project.
- S2-58: the contact address for the documents.
- S2-59 and S1-59: a time slot with the machine idle.

## Stability and security

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S0-02 | Confirm on the real client: login, inventory (4 pages + equipment), skills/affects, party, whisper, target with HP, appearance when taking off the armor | client-engineer | S | Checklist in `docs/qa/` with screenshots. Confirm whether party and whisper are really there. When taking off the armor, `PlayerEntity` sets `BodyPart = 0` and loses the appearance | to do. Includes **real client traffic capture** to decide Attack (8 vs 48 bytes), AttackBroadcast 0xDC, HackCheck (256) and ShopItem price (4 bytes): see `docs/qa/reference-client-validation.md` |
| S0-09 | Byte tests of the fork's packets with the original's sizes (`docs/qa/reference-client-validation.md`): SyncPosition, Affect*, Party*, Pvp, ItemDestroy, FlyTargeting, HackCheck, Shoot, TargetInfoLoad, ShopItem | protocol-engineer | M | One test per packet in `Tests/Core.Tests` with the expected size; the ShopItem test stops being tautological | in progress: `Tests/Core.Tests/OriginalPacketSizeTests.cs` has 27 tests for 26 packet types, all green. Each checks the total size, the header, the sub-header and the sequence byte in the CG packets against literals from the original, and the field offsets. HackCheck and ShopItem are missing, left for after the real client capture (S0-02); Attack and AttackBroadcast likewise |
| S0-10 | Organize the client: inventory of the reference client v1/v2 (versions, what is in each part, what is missing — the V2 -1-001.zip part), folder structure outside the repo, how to build and run the test client, and an evaluation of maintaining a client fork (see ADR-002) | client-engineer | M | Document in `docs/client/` (no assets or client code) and the reference server data (kept outside the repository) folder organized; recommendation approved by the tech-lead | blocked: VS 2022 Build Tools with C++ is missing (needs UAC, left for the owner). Kept outside the repo (rule 9) |
| S0-11 | Headless client `PacketLog` with a limit (configurable maximum count, drops the oldest) | protocol-engineer | S | Test: after N+1000 packets the log has at most N entries; 250 bots for 1 h without `PacketLog` memory growth (needed for S0-06) | to do |
| S0-12 | Confirm in S0-02 that the reference binary enters our server in clear and capture the 0xFB/0xFA key exchange against the original server in the VM, as test vectors (ADR-002) | client-engineer | S | Capture saved outside the repo; a note in `docs/qa/` with the result | to do |
| S1-01 | Per-connection input queue (bounded `Channel<T>`) and running the handlers inside the tick | server-core-engineer | L | No handler runs outside the simulation thread (assert in debug); scenario "250 bots entering and leaving the field of view for 30 min" without disconnections | in progress: step 1 (tick on a dedicated thread) and step 2 (S1-60) are done. Only S1-59 is missing: the real run of 250 bots for 30 min, only with the owner at the PC |
| S1-07 | Propose ADR-001 to the upstream project (discussion in its issues) before implementing S1-01 | tech-lead | S | Comment posted (with the owner's approval) and the maintainer's reply recorded in the ADR | in progress: comment posted, waiting for the maintainer. The owner decides whether this is still worth keeping now that Pallasite is a separate repository |
| S1-27 | Headless client: the comment of `CreateOrSelectCharacterAsync` says the kingdom can be chosen by sending one beforehand, but the method sends its own | protocol-engineer | S | Comment and behavior aligned (or a kingdom parameter), with a test if the behavior changes | to do |
| S1-52 | Limit on the number of elements of dynamic arrays (of elements that are not bytes) in the code generated by `DeserializeGenerator.cs` (`ponytail:` in the code), like the `CheckSize` of the bytes path. Only when an incoming packet uses them | protocol-engineer | S | Test: an incoming packet with a count above the limit closes the connection without allocating the array; valid counts keep being read | to do (waiting for an incoming packet that uses it) |
| S1-56 | `docs/docs/Configuration/game.md`, `Drops` section: the `OwnershipSeconds` description still says the owner's party picks up during ownership, but delivery to the party was removed | gameplay-engineer | S | The `OwnershipSeconds` description matches the code and its tests (during ownership only the owner picks up) | to do |
| S1-57 | LoadTest `Serve.cs`: the temporary folder `qc-loadtest-*` is left behind when startup fails; put the startup and the run in a `try/finally` | qa-performance | S | With startup failing (e.g. port in use), the temporary folder is deleted; the normal path stays the same | to do |
| S1-58 | Wrappers guide (`docs/client/direct3d8-wrappers.md`): say that enabling a wrapper is refused if there is already a `d3d8.dll` in the folder different from the included ones, and what to do in that case | client-engineer | S | The guide describes the refusal and the step to resolve it, with the same behavior as the scripts | to do |
| S1-96 | **Low priority.** `ClearPassiveAffects` does not cancel the events of the removed passives. Today it has no effect | gameplay-engineer | S | Test: after `ClearPassiveAffects`, no event of the removed passives is left in the `EventSystem` | to do |
| S1-110 | **Low priority.** Test of an invalid reload with the monitor already resolved: the callback throws `AggregateException` on the reload thread | server-core-engineer | S | Test that reproduces the case; the callback stops throwing on the reload thread and logs the error | to do |
| S1-113 | **Low priority.** The "read before spending" mutants of the book are only caught by the fixed tests; improve the property test to catch them too | qa-automation | S | With the order inverted in the code, the property test fails | to do |
| S1-133 | **Low priority.** Clear the cache of renamed players, only if some plugin reads `player:{id}` | persistence-engineer | S | Decision in the PR after looking for the readers; if there are any, a test: after renaming, the cache does not have the old name | to do |
| S1-134 | **Priority P3.** Validate the content of the item link in chat (the item exists and belongs to the player), an improvement the original does not make | security-engineer | S | Test: a link to an item the player does not have is refused or cleaned; a right link passes | to do |
| S1-136 | **Medium priority.** New character: `PlayerManager` (~line 146) puts the appearance/shape choice in `BodyPart`, but `BodyPart` must hold the armor's vnum. Investigate in the original the `part_base` and the `part_main` | gameplay-engineer | S | Decision in the PR with the original's reference; test: a new character has the right `BodyPart` and the appearance stays right | to do |
| S1-142 | Warp support in the headless client (receive the `Warp` and enter the new map again), to test a warp end to end in the E2Es | protocol-engineer | M | E2E scenario: a bot warps to another map, receives the `Warp`, enters the new map and the saved position is the destination's | to do |
| S1-145 | Respawn protection: whoever respawns in place is attacked right away by aggressive monsters; today it is a `TODO` in `PlayerEntity.Respawn`. The duration comes from the `balance-designer` | gameplay-engineer (with balance-designer) | S | Value decided by the `balance-designer`; test: during the protection an aggressive monster does not attack the player who respawned, and after it does | to do |
| S1-147 | Give-up rules of aggressive monsters: the 15 s count from the last hit the monster took, not from the one it dealt. Decide whether that is what we want. Add a test only for the 5000 rule and the case of two attackers in a row | balance-designer (the rule), gameplay-engineer (the code) | S | Decision recorded in the PR; test only of the 5000 rule; test with two attackers in a row | to do |
| S2-14 | TLS on internal connections (auth/game, MySQL, Valkey), option C of ADR-002 | devops-sre | S | Configuration documented and tested in Aspire | to do |
| S2-28 | **Priority P1.** Patcher endpoint with a signed manifest | devops-sre | M | The manifest is signed and verified; an altered manifest is refused; keys per realm; required-cipher indication; version that only goes up; short validity; documentation of the format | done on the server side: manifest and ECDSA P-256 signature, library in `Pallasite.Protocol`, the `manifest` tool, the headless client reads keys and mode from it (design in `docs/plan/ADR-006-signed-manifest.md`). To do: the private key permissions on Linux were not tested; use in the client and the patcher is for the `client-engineer` |
| S2-41 | **Low priority.** The "sync N" line of the bot's `SyncAsync` does not say which bot it is from; add the bot's identifier | qa-automation | S | The log line identifies the bot; no test changes result | to do |
| S2-44 | `CommandTeleportToAsync` failed once in 1429 tests and passed 182 repetitions in a row; cause still to be found | qa-automation | S | Cause in the PR and a test that shows it failing before the fix; 200 green repetitions in a row | to do |
| S2-45 | **Low priority (docs).** The line "Rotation with `next`: only after the manifest" in ADR-005 is out of date since the manifest went in | tech-lead | S | ADR-005 says what rotation already does and what is missing | to do |
| S2-55 | Operations guide: each channel runs as one process only, and only one login process runs the email worker (its rows have no claim) (its world state is in the memory of that process). How to start several channels, their ports and ids, and what goes wrong with two copies of one channel | devops-sre | S | Guide in `docs/docs/` reviewed against `Executables/`; the server refuses to start a second copy of the same channel id on the same cache, with a clear message | to do |
| S2-57 | Retention of the `Movements` table in production: how long it is kept, how old rows are archived or removed without breaking the append-only rule, and the size to expect per 1000 players | persistence-engineer | S | A written policy, a configurable setting and a command or job; a test that pruning keeps recent rows and never changes a row it keeps | to do |
| S2-58 | Contact address in `docs/` (security and conduct documents): put in the real one | devops-sre | S | No placeholder address left in the repository | to do (needs the address from the owner) |
| S2-70 | The CI check that starts the Docker image starts the auth image too, not only the game's | devops-sre | S | CI starts both images and fails if either ends at once; a deliberately broken auth image turns the job red | to do |
| S2-71 | A test that refuses a plain `BindConfiguration` in the options of the server: every options class goes through `BindOptions`, so a list in the configuration replaces its default. Follows PR 39 | qa-automation | S | The test fails on a class that uses `BindConfiguration` directly and passes on the current ones | to do (after PR 39) |

## Performance and load

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S1-46 | Explicit GC configuration, the same in `Game`, `Single` and the LoadTest, chosen by measurement: concurrent Workstation, Server with DATAS, Server without DATAS (`docs/research/technologies-2026-12.md`, section 2). Runs only with the owner at the PC (high load) | qa-performance | S | Report in `docs/qa/` with the three configurations at 250 bots (tick p99/max, period, GC pauses); `Game`, `Single` and LoadTest with the same choice | to do |
| S1-59 | Before/after measurement of the tick on a dedicated thread (S1-01 step 1): LoadTest with 50/100/250 bots, 5 min, `--concurrent-logins 1`, before and after the dedicated tick thread. Includes the repeat of the 250 bots left over from S0-06. Only with the owner at the PC | qa-performance | S | Report in `docs/qa/` with the tick period p50/p99/max, the `TickDuration` and `TicksLate` before and after; expected: period p50 near 10 ms and p99 below 43/56/100 ms | to do |
| S1-74 | **Low priority.** `InlineArray` in the write-behind `ItemOp`, to remove the allocation of arrays per operation. Only with a before and after benchmark | persistence-engineer | S | Write-behind benchmark before/after in the PR; no regression and with fewer allocations; write-behind and S1-48 tests green | to do |
| S1-83 | **Low priority.** Measure `Serialize_ShopOpen` with `--job medium`: with `--job short` the error is 3× the mean. Note: the 5 % A/B (rule 5) only holds with an idle machine and `--job medium` | qa-performance | S | Result with `--job medium` in `docs/perf/reference-benchmarks.md`, with an error below the mean; the A/B note in the same file | to do |
| S1-92 | **Low priority.** Each mob movement allocates a `CharacterMoveOut` (40 B) that cannot be reused, because `Send` serializes later. Requires changing the network layer; joins S2-01 | server-core-engineer | M | Mob movement benchmark without the per-packet allocation; the byte-by-byte tests of `CharacterMoveOut` stay green | to do |
| S1-122 | **Low priority.** Reuse the `DamageInfo` and the `AttackBroadcast` (ownership of the packets goes to the `Connection`) | server-core-engineer | S | Attack benchmark without per-hit allocations; byte-by-byte tests of the two packets green | to do |
| S2-01 | Batched sending per tick, coalescing by VID (only the last state of each entity) and output throttling; end of the per-connection send thread. Reading: one read per batch with a fixed buffer per connection, instead of the planned `PipeReader`: a backpressure cap (e.g. 64 KiB / 32 KiB) and the maximum of 4096 checked before asking for the body; sending with one write per connection per tick | server-core-engineer (with protocol-engineer) | M | Bytes/CPU per player measured before and after; the client lag stops growing with play time; the S1-06 tests stay green with buffered reading | in progress: done the batched sending per tick in a single write per connection (`Hosting:MaxQueuedSendBytes`) and the reading with one buffer per connection (64 movements together from 3.37 to 0.46 us per packet). `System.IO.Pipelines` was not used: the prototype gained little. Missing: coalescing by VID (postponed until the load test), throttling and measurement under real load. Batched sending worsens the p99 at 20 × 200 (from ~127 to ~190 us) and the mean at 20 × 50 (from ~15 to ~28 us), with an exception to the 5 % rule accepted by the project owner; the measurement with bots is missing |
| S2-02 | Dictionary by VID and sectree; AI near players; configurable tick | server-core-engineer | L | 500 bots, tick p99 < 20 ms | in progress: done the sleep of idle monsters, the dictionary by VID (`GetEntity` with 4000 monsters from 1.47 us to 2.9 ns), the configurable tick (`Game:TickRate`, 25 to 100, 100 by default) and the timer fallback. Respawn only near players was measured and dropped (under 1 % of the tick). Missing: the measurement with 500 bots (S2-59) |
| S2-15 | Try the .NET 11 async runtime in a PR that only touches `Directory.Build.props` (`docs/research/technologies-2026-12.md`, section 1). The report uses two different switches: `<Features>runtime-async=on</Features>` to turn it on and `<UseRuntimeAsync>false</UseRuntimeAsync>` to go back. The PR confirms which one the `global.json` SDK accepts and uses the same one both ways | qa-performance | S | LoadTest before/after with allocation/s and GC; the switch used is confirmed in the PR and turning it off goes back to the previous behavior; decision in the PR | to do |
| S2-46 | Repeat the cipher-on benchmark (`CipherBenchmark`) with an idle machine; the values taken so far come from a short noisy run | qa-performance | S | Table with the cipher on and off, in alternating pairs, with a 95 % interval; no regression above 5 % with the cipher off | to do |
| S2-59 | Load test on a quiet machine, with the owner away from it: 50/100/250/500 bots, cipher off and on, one run each. Gives the pending numbers of S1-59, S2-01, S2-02 and S2-46 | qa-performance | S | Report in `docs/qa/` with tick period p50/p99/max, `TickDuration`, `TicksLate`, bytes and CPU per player; tick p99 below 20 ms with 500 bots | to do |

## Protocol and client compatibility

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-21 | Anti-cheat CG packets without a handler: 116 and 200–204. Read with the client's size and decide, packet by packet, what is checked | security-engineer | S | Byte-by-byte test of each; decision per packet in the PR; E2E: the normal client sends them and is not disconnected | to do. The packets are read (PR 1); what is checked, packet by packet, is still to decide |
| S2-22 | `ENABLE_*` fields active in the client and still to be handled: `ITEM_DROP` 12 with the cheque, `MYSHOP` 55 with the days and the cheque of each item, `PRIVATESHOP_SEARCH` with the minimum and maximum cheque. Goes in when these packets are registered (S2-18, S2-20) | protocol-engineer | S | Byte-by-byte tests with the conditional fields, compared with the client's layout | to do |
| S2-23 | `TPacketGCShop` (GC 0x26): the subheaders END 1, UPDATE_ITEM 2, UPDATE_PRICE 3, OK 4, SOLDOUT 6, INVALID_POS 8, SOLD_OUT 9, START_EX 10, NOT_ENOUGH_MONEY_EX 11 and the cheque ones 12/13 are missing; on the CG side (0x32) `SELL` 2 is missing | protocol-engineer (with gameplay-engineer) | M | Byte-by-byte test per subheader (rule 4); E2E: selling through `SELL` 2 works, and buying the last item of a limited shop sends the SOLDOUT | to do |
| S2-30 | **Priority P2.** `TIME_SYNC`: synchronize the client's clock with the server's | protocol-engineer | S | Byte-by-byte test of the packet (rule 4); E2E: the headless client receives and applies the time | to do |
| S2-31 | **Priority P3.** Crash reports: receive and store the reports sent by the client | devops-sre | M | Documented endpoint; the reports are stored without personal data; size and cadence limit | to do (see S2-69 for the user name) |
| S2-69 | Crash reports without the user's name: paths and messages in a report are cleaned of the user name and the machine name before they are stored. Depends on S2-31 | devops-sre | S | A test with a report that has a home folder path stores none of it; nothing else in the report changes | to do |
| S2-36 | Layout of Attack CG 0x02 (48 bytes in the fork, 8 in the upstream project) and AttackBroadcast GC 0xDC: decide with the real client traffic capture of S0-02, as in ADR-002 (already noted in `docs/qa/reference-client-validation.md`). Depends on S0-02 | protocol-engineer | S | Decision in the PR and in `reference-client-validation.md`; byte-by-byte test of the chosen layout (rule 4) | to do |

## Player texts and languages

Done: the account language, `/language` and compile-checked texts. To do: move what is still in the code.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-51 | **High priority.** Move the player messages still written in the code (about 230) to `Texts`, feature by feature (chat, items, trade, shops, party, guild, quests, commands), each in Portuguese and English. The mechanism (account language, `/language`, compile-checked texts) is done | gameplay-engineer | M | A test that scans the handlers finds no text for a player outside `Texts`; every key exists in `pt` and `en`; a bot with `/language en` receives English and one with `pt` receives Portuguese on one E2E per feature | in review (PR 32) |
| S2-52 | Quest texts built from quest data, on top of `Texts` (pt and en): dialogues, letters, counters and rewards come from the quest data, not from one text per sentence in the code. QM-10 uses it. Depends on S2-51 | gameplay-engineer | S | A quest in the data shows its text in both languages; the limits of `writing-guide.md` (50 per line, 28 in the title, 16 in the counter) are checked by a test | to do |

## Server features (old-school parity first)

Phase 2 spec: `docs/design/client-systems.md` (`game-designer`, 20 Dec 2026). Each item that touches packets brings byte-by-byte tests in `Tests/Core.Tests` with the C++ struct (rule 4) and each feature a headless E2E scenario (rule 6). The data (`item_proto`, `mob_proto`, `item_attr`, `dragon_soul_table.txt`, `blend.txt`, quests) is not in the repo.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-32 | **Medium priority.** Guild wars like the original; with them, refusing guild invites during war and the invite block (what was left of S2-07) | gameplay-engineer | L | Tests per war rule; invite refused to a guild at war; invite refused with the invite block on | in review (PR 17) |
| S2-66 | Split `GuildWarManager` in smaller parts (declaration, timers, score and ladder). Depends on S2-32 going in | gameplay-engineer | S | No behaviour change: the guild war tests and E2E stay green; no class above 400 lines | to do |
| S2-67 | A server command to sort the bag; the client's sort button waits for it | gameplay-engineer | S | Byte test of the command; E2E: a bot with a messy bag sorts it, stacks join, nothing is lost, and the result equals the database after a relogin; held items stay where they are | to do |
| S2-68 | Hunter rule against parked party accounts: a party member only shares the experience of a kill if they took part in it (damage or being near, in combat). Needs the decision of the `game-designer` on the exact rule | gameplay-engineer (with game-designer) | S | Tests: a member that is far or did nothing gets no share and does not lower the others'; a member that took part gets it; the rule is in `docs/design/` | to do |
| S2-72 | Party roles other than the attacker, as the client shows them, with their rules. First use: the attack bonus of BAL-13 | gameplay-engineer | M | Tests per role: who may set it, what it changes, what happens when the member leaves or the leader changes; byte tests if a packet changes; E2E with two bots | to do |
| S2-54 | **Decision for the owner.** What a hidden or GM-invisible player is: who sees whom (monsters, players, party, guild, whisper, friends list, shops), whether they can be targeted, attacked or traded with, and what happens when they attack | game-designer (decision: the owner) | S | A short spec approved by the owner, with one rule per line; then a test per rule | to do (waiting for the decision) |
| S2-11 | Close S1-09: monster skills. Attack, support and charge skills are done, with the grandmaster cost from data and the cast speed from items. The monster skills (`mob_skill`) go in behind an option that is off until the owner decides (see CT-10) | gameplay-engineer | M | Tests: with the option off nothing changes; with it on a monster uses the skills of its data with their range, cooldown and effect, one test per skill kind | to do (waiting for the owner's decision before the option is turned on) |
| F2-06 | Mount costume: follower mob (proto VALUE1), `/ride` with affects 221 and 533, `MountVnum` in the character packets, spec blocks (OX, arena, polymorph), `/ride` rate limit. Depends on F2-05. Notes from the F2-03 review: the polymorph uses 2·level + 2·ST of the polymorph; mounted, the stats become the horse's when they are higher | gameplay-engineer | M | Byte-by-byte test of `CharacterInfo` with `MountVnum`; E2E scenario: wearing the mount makes the follower appear; `/ride` sends the `MountVnum` to the neighbors and applies the bonuses; removing the item dismounts | to do |
| F2-07 | Dragon Soul stones, base: window 5 (1152 cells with Mythic), decks 0/1 (cells 212–223), qualification (affect 540), activation by `/dragon_soul a` and `/dragon_soul d` (affects 541/542), time on socket 0 spent in the tick, stone bonuses through the F2-02 engine, `ItemUseToItem` CG 0x3C for recharge. Depends on F2-02 | gameplay-engineer | L | Byte-by-byte test of `ItemUseToItem` (7 bytes + sequence) and of `SetItem` with window 5; tests per rule (stone in a slot of the wrong subtype refused, cells 212–223 of window 5 do not count as equipment); E2E scenario: a stone in the activated deck 0 gives the bonus and 60 s later socket 0 went down by 60 | to do |
| F2-08 | Dragon Soul stones, refining: `TPacketCGDragonSoulRefine` CG 0xCD (47 bytes) and `TPacketGCDragonSoulRefine` GC 0xD1 (5 bytes); grade (including Legendary → Mythic), step and strength with the tables of `dragon_soul_table.txt`; distance to the alchemist on each request; extraction. Depends on F2-07 | gameplay-engineer | M | Byte-by-byte tests of both packets and of each reply subtype; tests per rule (repeated cells count once, equipped stone refused, fee only charged with the item created); E2E scenario: two equal stones and the success seed go up one grade; far from the NPC the request is refused | to do |
| F2-09 | Gift (item box): `player_gift` table, protocol through chat commands (`gift_info`, `gift_item`, `/gift_get`, `/gift_refresh`), atomic collection (only delivers if the row was waiting and belongs to the player) | persistence-engineer | M | Format tests of the chat commands; concurrency test: two collections of the same row only deliver one; E2E scenario: a yang row created for the bot shows up in the box and the collection adds the yang | to do |
| F2-10 | Offline shops: `TPacketCGMyShop` CG 0x37 (36 + N × 17), shop items with won (47 bytes), `TPacketGCShopSign` GC 0x27 (38), NPC 30000, `shop_cost`/`shop_limit`, maximum of 40 items and of shops per player, sales to the gift, a single core owning each shop (Redis lock). Depends on Phase 2 item 1 (private shops), F2-09 and F2-12 | gameplay-engineer | L | Byte-by-byte tests of the three packets; tests per rule (41 items refused, repeated cell refused, equipped/locked item refused, price above the maximum refused, won only collected by the owner); E2E scenario: the owner opens the shop with 2 items and leaves, another bot buys 1 and the yang shows up in the owner's box | to do |
| F2-11 | Shop search: CG 0xD8 (64), 0xD9 (1), 0xDA (6) and GC 0xD8 (3 + N × 76), 0xD9 (1); requires the magnifying glass/glass in the inventory, a result limit and a rate limit; the purchase carries the vnum and the price the buyer saw. Depends on F2-10 | gameplay-engineer | M | Byte-by-byte tests of the five packets; tests per rule (search without a magnifying glass refused, results above the cap cut, purchase with a changed price refused); E2E scenario: the bot searches by name, sees the other bot's shop and buys remotely with the glass | to do |
| F2-12 | Won (cheque): `EPoint.CHEQUE = 145` and a column on the player, maximum 999, exchange at the NPC (1 won = 100,000,000 yang; 3 % yang fee when exchanging to won), won on the ground (item 80020), won in trades (subheaders CG 6, GC 8 and 9). Depends on S2-16 and trades (Phase 2 item 1) | gameplay-engineer | M | Byte-by-byte tests of the `CharacterPointChange` of point 145 and of the trade subheaders; tests per rule (maximum checked before debiting, overflow refused); E2E scenario: exchanging 1 won takes 103,000,000 yang and gives 1 won; the dropped won is picked up by another bot | to do |
| F2-13 | Energy system: `EPoint` 128, type `BLEND` (27), `blend.txt`, affect 531, "bonus over bonus" in the F2-02 engine (a single path, without the original's double bonus), values limited to `blend.txt`. Depends on F2-02 | gameplay-engineer | M | Byte-by-byte test of `AffectAdd` with affect 531 and point 128; tests per rule (no stacking, forged value refused); E2E scenario: a 5 % crystal raises the equipment bonuses by 5 %, a recalculation in the middle does not double them and after 1800 s they go back to the value | to do |
| F2-14 | Old pet: quest item → follower mob (map on the server), one pet at a time, item bonuses while summoned through the F2-02 engine, disappears if the item leaves the inventory. Reuses the F2-06 follower | gameplay-engineer | M | Tests per rule (second pet refused, dropped item unsummons in the same tick); E2E scenario: using the item makes the pet appear and raises the points; dropping the item removes the pet and restores the points | to do |
| F2-16 | Shining: client-only. Confirm that the shining table is in the pack and that the vnums sent in the parts (including the F2-05 costumes) show up with shining | client-engineer | S | Checklist with screenshots in `docs/qa/` (weapon and armor with shining, and a weapon costume) | to do |
| F2-18 | **Medium priority (Phase 2).** Rest of F2-02, part 2: accessory subtypes; regenerations, HP/SP steal and immunities; STR/DEX/CON/INT from items (the `/stat` limit uses the real value, without the items). Depends on F2-02 | gameplay-engineer | M | Tests per rule: each bonus has an effect on the server; `/stat` keeps using the real value; equipping and removing restores the points | to do |
| F2-19 | **Low priority.** `ApplyAddon` of items with `sAddonType`: not done because `ItemData` does not read that field (a gap left from F2-17) | gameplay-engineer | S | `ItemData` reads `sAddonType`; an item with an addon receives its bonuses when created, with a table test and a fixed seed | to do |
| F2-20 | **Low priority.** Follow-ups of F2-03: startup warning for protos with element applies above the cap; `GetMobDamageRate` (event rate); the marriage bonus in the attack calculation; the skill element resistance is only wired in `Entity.SkillElementResist` (it is still to be used when there is skill damage on the server) | gameplay-engineer | M | Tests per point: the warning shows up with a proto above the cap; the event rate changes the mobs' damage; the marriage bonus adds up as designed; the resistance enters the skill damage | in progress: `GetMobDamageRate`, the warning for applies above the cap and the `BattleSettings` reload (S1-106) are done. The marriage bonus and the element resistance to skills are missing |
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
| CT-09 | Portals and transport areas | gameplay-engineer | M | E2E: stepping on the portal changes map; far away it does not | to do |
| CT-10 | Monsters: regeneration, attack speed, abilities and states the data already has (depends on S2-11) | gameplay-engineer (with balance-designer) | L | A test per field; it changes combat: owner's decision first | to do |
| CT-11 | Budget simulator: time to kill, gain per hour, value of the drops (depends on CT-02) | balance-designer | M | Runs over a pack and writes the table of section 5.1; the approved targets stay in the validator as warnings | to do |
| CT-12 | Write `server_attr` from an open format | server-core-engineer | M | Round trip equal cell by cell on a test map | to do |
| DG-01 | ADR of the instances: position, place, saving, cores | tech-lead | S | ADR accepted, with section 4.3 of the plan | to do |
| DG-02 | Map instances: explicit destination when creating entities, shared attributes, a single metric, clean closing (depends on DG-01) | server-core-engineer | M | Two instances of the same map do not see each other; closing leaves zero entities and events; benchmark with no regression above 5 % | to do |
| DG-03 | Entry and exit: NPC, checks, group confirmation, ticket, transport (depends on DG-02 and QM-03) | gameplay-engineer | M | Entry E2E; each refusal tested without charging | to do |
| DG-04 | Place, saved position, connection and server drop (depends on DG-03) | persistence-engineer (with gameplay-engineer) | M | E2E: coming back within 3 minutes, coming back late and killing the server | to do |
| DG-05 | Phase engine, clocks and doors, from JSON (depends on DG-02 and CT-03) | gameplay-engineer | M | A test definition with each action and condition; the closed door blocks players and monsters | to do |
| DG-06 | Boss with thresholds and return to its spot (depends on DG-05) | gameplay-engineer | M | Each threshold only once; adds cleaned up | to do |
| DG-07 | Daily limit and individual reward, which can be collected later (depends on DG-03, QM-03 and QM-08) | gameplay-engineer (with persistence-engineer) | M | Property test: never duplicates or loses; the day changes at 06:00 with a fake clock | to do |
| DG-08 | Headless client: dialogues, map change and chest; full scenario (depends on DG-05 and QM-11) | protocol-engineer (with qa-automation) | M | The list of section 5.6 runs green | to do |
| DG-09 | Load with instances (depends on DG-05) | qa-performance | S | 30 instances with 240 bots within the tick targets; stable memory after 500 openings and closings | to do |
| DG-10 | Security review of the dungeons (depends on DG-07) | security-engineer | S | List of attempts with tests, all green | to do |
| DG-11 | Spec, lines and balance of the first dungeon (depends on CT-11) | game-designer (with quest-designer and balance-designer) | S | Spec with numbers and the chosen map, approved by the owner | to do |
| DG-12 | Pack of the first dungeon (depends on CT-01 to CT-05, CT-07, CT-08 and DG-01 to DG-11) | gameplay-engineer | M | The list of section 5.6 green and 5.8 complete; played by the owner | to do |
| DG-13 | Dungeon on another core: shared group and place in the cache (depends on DG-04). Only if one core is not enough | server-core-engineer | L | E2E with two cores | to do |

## Quests

From the `quest-designer` (context in `docs/design/quests/`). The IDs `QM-xx` (engine) and `QC-xx` (chain 01) are kept so references in the documents stay right. The full criteria are in `docs/design/quests/items-for-the-producer.md`; the QC items use as criterion the "E2E scenario" of each quest in `chain-01-the-village-bell.md`. QM-01, QM-02 and QM-03 are done.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| QM-04 | Engine events per player and with a condition: `kill` (also for the group on the same map and nearby), `login`, `logout`, `levelup`, `use`, `equip`, `shop_buy`, `skill_up`, `duel_end`, `party_join` | gameplay-engineer | M | A test per event with what fires and what does not. E2E: the `kill` of a 101 reaches the test quest, also to a group member next to them and not to one 10,000 units away | to do |
| QM-05 | Quest drops per quest and step (vnum, item, probability, maximum), only for whoever has the step active and with an owner; closes the `todo` of `MonsterEntity.Die` | gameplay-engineer | S | Tests: without the quest it never drops; at 100 % it always drops; once the player has as many as they need, it stops dropping. E2E: step 2 of M4 with a forced drop | to do |
| QM-06 | Letters and quest window: `QuestInfo` (GC 81) and the real handler of `ScriptButton` (CG 66) | protocol-engineer and gameplay-engineer | M | Byte tests of the two structs with each combination of flags (rule 4). E2E: the bot receives M1's letter, clicks it, receives the text and stays connected | to do (CG 66 is registered and ignored, it no longer closes the connection) |
| QM-07 | Arrows and places: `TargetCreate` (GC 125), `TargetUpdate` (GC 123), `TargetDelete` (GC 124) and the "arrived at the place" event in the validated movement | protocol-engineer and gameplay-engineer | M | The `client-engineer` first confirms the size of `TargetUpdate` in the build. Byte tests of the three. E2E: M1's arrow, the bot walks to the point and receives the `TargetDelete` | to do |
| QM-08 | Per-player timers in the tick (cancelled on logout) and server timers; configurable daily reset (`Game:Quests:DailyResetTime`, 06:00 `Europe/Lisbon`) with `TimeProvider`. Depends on S1-60 | gameplay-engineer | M | Tests: a 5 s timer fires once; logout cancels; reset at 06:00 also on the clock change. E2E: D1 scenario | to do |
| QM-09 | Server and per-kingdom flags (`game_flag`) with cache, write-behind and `/eventflag` only for GMs | gameplay-engineer | S | Tests: 100 simultaneous additions give 100; the value survives a restart; a normal player has no permission. E2E: step 4 of M7 | to do |
| QM-10 | Quest texts out of the code: one file per quest and per language, loaded at startup, with a warning when a key is missing and the limits of `writing-guide.md` (50 per line, 28 in the title, 16 in the counter). The `tech-lead` decides the format | gameplay-engineer | S | Tests: the quest shows the text from the file; a 51-character line fails at startup in development and warns in production; swapping the file does not require recompiling. E2E: the bot opens a dialogue and receives the text from the file | to do |
| QM-11 | Headless client for quests: read `QuestScript` and `QuestInfo`; `AnswerAsync`, `ContinueAsync`, `ClickLetterAsync`, `GiveItemAsync` | protocol-engineer (with qa-automation) | S | Tests in `Tests/HeadlessClient.Tests` with recorded packets; the QC scenarios are written only with this API | to do |
| QC-01 | M1 Recém-Chegado (`sino_01`). Depends on QM-01, 02, 03, 04, 10 and 11 | gameplay-engineer | S | New bot: Capitão → Guarda (5× 27001) → 10 Cães Selvagens → Guarda; XP +1,000, Yang +1,000; leaving in the middle keeps the counter | to do |
| QC-02 | M2 Bem Equipado (`sino_02`). Depends on QC-01 | gameplay-engineer | S | Buys a 27001 at 9003, receives and wears the class helmet at 9002; without Yang the step does not advance | to do |
| QC-03 | M3 Os Dois Caminhos (`sino_03`). Depends on QC-02 | gameplay-engineer | S | Chooses the path at 9006 (`ChangeSkillGroup`), levels up an ability, 15 Lobos; whoever already used `/skillgroup` does not see the choice | to do |
| QC-04 | M4 O Badalo Rachado (`sino_04`). Depends on QC-03 and QM-05 | gameplay-engineer | S | Forced drop of 30028, deliveries of 3 and of 4 (1 is left), class weapon; two deliveries at the same instant are charged once | to do |
| QC-05 | M5 A Pedra Caída (`sino_05`). Depends on QC-04 | gameplay-engineer | S | Two bots in a group destroy an 8002 and both advance; a third outside the group does not | to do |
| QC-06 | M6 A Prova do Capitão (`sino_06`). Depends on QC-05 | gameplay-engineer | S | A finished `/pvp` duel between different accounts counts, between characters of the same account it does not; 20 Lobos Cinza | to do |
| QC-07 | M7 O Sino Volta a Tocar (`sino_07`). Depends on QC-06 and QM-09 | gameplay-engineer | S | 15 Lobos Alfa Cinza; another bot on the map receives the bell's message; the kingdom flag goes up by 1 | to do |
| QC-08 | D1 Ronda ao Anoitecer (`sino_d1`). Depends on QC-07 and QM-08 | gameplay-engineer | S | The patrol once a day; with the `TimeProvider` after 06:00 Lisbon time it is available again | to do |
| QC-09 | Letters and arrows across the whole chain. Depends on QC-01 to QC-08, QM-06 and QM-07 | gameplay-engineer | S | Each step shows the letter with the right title and counter and the arrow at the NPC of the player's village, on the three maps | to do |

## Balance

From the study by the `balance-designer` (`docs/design/game-loop-and-balance.md`, section 6). Order: BAL-01 → BAL-09 → BAL-07; BAL-04 → BAL-05; BAL-11; BAL-10 before the closed beta; BAL-12 before the open beta.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| BAL-07 | Economy telemetry (table of section 5.4) in `GameServer.Meter`, without allocations in the tick, and inflation and concentration alerts | devops-sre (with gameplay-engineer) | M | The metrics show up in Prometheus/Aspire; a tick benchmark with the metrics does not regress more than 5 %; test: buying, selling and picking up gold moves the right counters; the alerts are documented | in review (PR 34) |
| BAL-08 | Extract the missing the reference client data to the resources folder (outside the repo): the `shop`, `shop_item`, `refine_proto` and `skill_proto` tables from the MySQL dump (part 002) and the VM server's drop files, if they are filled in there | persistence-engineer | S | Files in the reference server data (kept outside the repository)db/` with a note in the resources `README`; nothing in the repo; the analysis script now reads `refine_proto` and `shop` and the study is updated with the refining and potion costs | to do |
| BAL-09 | Our own drop tables (written by us, not copied): the ones still unfinished. Only 86 of 5,811 items have a known way to be got today. books, soul stone, scrolls, materials per map and metin stones from 75 to 105, with the targets of section 5.2, in the formats `DropProvider` reads. Depends on BAL-01 | balance-designer (with gameplay-engineer) | M | The files load without warnings; a simulation of 100,000 kills per range (script or test) stays within ±10 % of the targets per hour; no line copied from the original | to do |
| BAL-12 | Content hole at 70–78 (section 2.2): spiders 2 (mobs of level ~64) are below the player and the Exile Caves 1 (~85) are still 8 or more levels above; the 71–80 range takes 456 h against 110 h at 61–70. A map or a dungeon around level 75 (mobs from 72 to 78), with a spec from the `game-designer` and quests from the `quest-designer` | game-designer (with quest-designer and balance-designer) | M | Spec with map or dungeon, mobs and levels; with the proposed spawns, the script's model gives the 71–80 range at most 1.5 times the hours of the 61–70 range (today 4.1 times) | to do |
| BAL-13 | **Medium priority.** The party's attack bonus, from the leader's skill. The rule and eight worked examples are written (PR 29); it needs party roles first (S2-72) | gameplay-engineer (with balance-designer) | S | Table tests from the worked examples: the bonus holds with the attacker role and the leader near, online and alive, and enters after the hit rate and before the percentage bonuses and the defense | to do (waits for S2-72) |
| BAL-14 | **Medium priority.** Penetration resistance passive on normal hits, which was left out of BAL-06  | gameplay-engineer | S | Table test: with the passive, the penetration of normal hits goes down as in the original; without it, equal to today | in review (PR 37) |
| BAL-15 | **Medium priority.** Limits on the summed bonuses in fights between players | gameplay-engineer (with game-designer) | S | Defined after the owner's decision | waiting for the owner's decision |

## Management API and web interface

The API reads, commands and player accounts are done (ADR-007, parts 1 to 3), and so are rankings, logins and personal data (PR 16). The web interface is one big item, to be detailed when the study arrives.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-47 | **Big item, to be detailed when the study arrives.** A web interface for managing the server. Depends on S2-63 and S2-64 (the logs and the sanctions it needs are done) | tech-lead (with tech-scout and art-director) | L | To be defined after the study: scope, design, authentication and audit | to do |
| S2-63 | Management API, part 4: a read of the item movements (S2-48). Rankings, logins and personal data of an account are done (PR 16); a fix of the login records at the stop and of a failed ranking read is in review (PR 30) | persistence-engineer | M | Read routes per credential with tests of what each credential may see; nothing that identifies a player is returned to a credential that has no right to it | in progress |
| S2-64 | Real deletion of accounts: when the 30 days of a requested deletion are over, a job deletes the account and its personal data, keeping only what the audit needs in a form that no longer identifies the person | persistence-engineer (with security-engineer) | M | Tests with a fake clock: nothing is deleted before the due date; a cancelled request is kept; after the job no row identifies the account; the item movements stay | to do |
| S2-65 | **Low priority.** Password recovery: a request is dropped while the login server does not know the staff list; keep it until the list is back. Codes hashed with a server secret (HMAC) once the configuration has one that fits | persistence-engineer | S | Test: a request made without the list is answered by email after it returns; the codes cannot be recomputed from the database alone | to do |

## Client and art

The work is done outside the repo (rule 9); only documents in `docs/client/` go into the repo. Plan in `docs/client/art.md`.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| AR-01 | Client starting in PT and fixed locale (translation errors and texts of the new systems) | art-director | M | The client starts in PT; checklist with screenshots in `docs/qa/` of the main windows without English texts or translation errors | in progress (outside the repo): PT-PT with the term "Guild" and `MONETARY_UNIT2` = "Cem Milhões" (the owner's decision) |
| AR-02 | UI scale for 1080p and 1440p (today Tahoma 12 px and fixed windows for 1024×768): larger font through the locale as an interim step, then scaling | art-director (with client-engineer) | M | Screenshots at 1080p and 1440p in `docs/qa/` with readable text and windows without cuts | to do |
| AR-03 | Path A for new models: Blender → glTF → LSLib → `.gr2`, without the RAD SDK. Updates the decision "do not produce new `.gr2`" of `docs/client/art.md` | art-director (with client-engineer) | M | A test model made in Blender, with an animation, shows up in the client; steps, versions and licenses of the tools in `docs/client/` | to do |
| AR-04 | Path D: replace Granny in the client with open libraries (cgltf + ozz-animation) and read glTF. Depends on S0-10, blocked by the installation of VS 2022 Build Tools with UAC | client-engineer | L (or more) | The built client loads a model and an animation in glTF; decision and licenses in `docs/client/`, with no client code in the repo | to do (blocked by S0-10) |
| AR-05 | Client modernization study (a new agent does the study) | client-engineer | M | Report in `docs/client/` with options, risks, licenses and a recommendation; no client code or assets in the repo (rule 9) | to do |

## Postponed

Postponed by ADR-005: the new negotiated cipher took their place.

| ID | Title | Owner | Est. | Acceptance | Status |
|---|---|---|---|---|---|
| S2-12 | Cipher spike (ADR-002): the 14 algorithms in CTR in .NET (BouncyCastle or other) give the same bytes as Crypto++; confirm MARS and the Crypto++ default parameters (RC5 rounds, TEA variant) | protocol-engineer | S | Test per algorithm with known vectors; list of what is missing | postponed (ADR-005): the new cipher (S2-27) goes first |
| S2-13 | Option B of ADR-002: 0xFB/0xFA key exchange and per-connection cipher on the server and in the headless client, switched on by configuration (including the Pong with a sequence byte when the cipher is on); mandatory in production before the open beta. Depends on S0-12 and S2-12 | protocol-engineer | L | Test with the VM vectors; E2E scenario of encrypted login; benchmark with no regression > 5 % | postponed (ADR-005): the new cipher (S2-27) goes first |

## Decisions

- `SecureRandom` stays in production; the injected `Random` (S1-81, S1-98) serves the tests.
- The game stays as close as possible to the original (the owner's decision). In F2-03, element and race bonuses follow the original's formula (element only).
- Game locale in Portuguese (PT-PT, but with the term "Guild"; `MONETARY_UNIT2` becomes "Cem Milhões", AR-01) and English; everything else in the project is in English.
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

In review now with no row of their own above: PR 30 (login records at the stop), PR 31 (a tool that writes the data of a server for a wiki, and the grades of the spirit stones), PR 35 (the block on duels ends with the session), PR 38 (the database refuses two items in one cell), PR 39 (a list in the configuration replaces its default).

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
