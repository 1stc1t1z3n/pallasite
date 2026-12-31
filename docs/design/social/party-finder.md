# Party finder: a window to look for a party for a dungeon or a boss (PF-01 to PF-07)

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Author: `game-designer`, 22 Dec 2026. State: **proposal for the tech-lead**. Nothing here is built. It rests on [instances.md](../dungeons/instances.md) (the dungeons),
[why-not-now.md](../client/why-not-now.md), [visibility.md](../world/visibility.md) and the parties as they are in `main` (`f444516d8`).

**For the player:** open the window, pick a dungeon or a boss, see what it drops at your level and which parties look for people: who is in them, their class and level. Ask one to take you, or
list your own party and choose who comes. Then everybody walks there, as always.

**Decided**
- Simple and useful (the owner). A listing is a party, its **target** and its members who are online (name, class, level, who leads), **on or off**. No notes, no wanted classes, no level or places set by the leader.
- Two kinds of target: a **dungeon** (its difficulties, when one has them, show as one entry) or a **boss of a map**. A dungeon filters by its own level and size, a boss only by what a party already asks. No parties to hunt on a map.
- One open request for each player. The leader accepts or refuses each one.
- A member may hide his name in a listing. Nobody is asked before one.
- The window only **makes parties**. It takes nobody anywhere, and the members still answer Enter or Refuse at the guard of a dungeon.
- The server does not tell whether a boss is alive.

**In short**
- Only the player's own kingdom, because a party cannot mix kingdoms.
- The drop rates are the server's own, at the level of who looks. No file is read in the tick.
- Packets of ours, that the original client never gets. Listings live in memory: a restart ends them.

## 1. What a party is today (read in the code)

| Question | Today | Here |
|---|---|---|
| Kingdoms | `PartyRules.CheckJoin` refuses two kingdoms | same: other kingdoms' listings are not sent, nor counted |
| Levels | at most 30 between the leader and the guest | same, and the range of the dungeon, if it is one |
| Size | 8, offline members counted. A party exists from 2 on | a player alone may list; the first one accepted makes the party |
| Distance | **none**: inviting and accepting look in the whole process, on any map. (The original client can only click on who it sees) | one may join from any map of the process |
| Leader leaves | the party is disbanded, nobody inherits it | the listing ends too |
| Logout | the member stays, as offline; a map change is a logout and a login | a listing outlives a map change (60 s) |
| Blocks | the option window has a bit for requests to join a party. There is no list of blocked **persons** | the bit is obeyed |

## 2. The targets

The catalogue is made once, at the start. Its order in the window is by kind.

| | Dungeon | Boss of a map |
|---|---|---|
| Which | every file of `dungeons/` | each monster of rank boss or king (`EMonsterLevel`; no metins) that a spawn file of a map of this process puts there, alone or in a group (opened by the group tables). On two maps: two entries |
| Name | the client's text for its `id` | the client's name of the monster |
| Map | the guard's, in the client's text | the map whose spawn file has it |
| Level | the range of `entry` | the monster's own, in `mob_proto`. Shown, never a filter |
| Players | `minPlayers` to `maxPlayers` | 1 to 8 |
| Comes back after | - | the `time` of its line in the spawn file (the least and the most, if it has several). It is the setting, not a countdown |

- **Later: difficulties.** No dungeon has two yet, so nothing is built and the byte stays 0. When one has, its difficulties are sent as entries with the **same `id`** and another `difficulty` (each with its number, levels and drops), and the window shows equal ids as one. No packet changes. The file, and whether they share a guard, are decided then.
- **Alive or dead is not told**, nor when it died, nor the place on the map: that would make a boss timer of the window. The map and the time are already in the wiki export.

## 3. The rules

**Core, not a feature** (ADR-008): it needs `WhyNot`, the dungeons, the drop tables and the way into a party, and none is in the contract. One `PartyFinder` in
`Game.Server`, in the tick only, with no `await`. Switch: `Game:PartyFinder:Enabled`, **off** by default; the packets are then answered "closed".

**Listing.** The first that fails is the answer, with the name if it is a member's:
1. he has no party, or leads it; no entry of his party waits for answers at the guard;
2. the target is in the catalogue; he and every online member have no place in a copy or an arena and, for a dungeon, are in its level range;
3. there is room: members below 8, or the dungeon's `maxPlayers` if it is less;
4. his option window does not block requests to join (the text says how to change it);
5. `WhyNot(Activity.FindParty)` is null (a new activity with the full list: dead, trade, shop, storage, dialog...) and he is in no duel or guild war fight. Fighting **monsters** is allowed: people look for a party while they hunt.

**The members.** Only who is **online** has a line. The others are a number, "+2 offline", because they take places. A member hidden by a skill or by the staff's invisibility (S2-54, not built) counts as offline. While the leader himself is out of the world or hidden, the listing is not shown.

- **Told:** each member reads a line of chat when the party is listed, when he joins a listed party or comes back to one, and when it ends. **At most one line a minute for each member**: what happened in between comes with the next one, as it is then. Until a member was told, his line has no name.
- **Hidden name:** one click ("hide my name") and for the rest of this listing he shows as class and level, also after a new login. The leader cannot: it is his listing. With the original client there is no such button; who does not want it speaks to the leader or leaves the party.

**Asking.** Rules 2 (for himself) and 5, plus: no party, no listing of his own, no other open ask, `CheckJoin` with the leader, room, and, for a dungeon, no prize waiting at the guard (DG-07: he could not enter).
- **The reasons he reads are about himself or what the list shows:** level, kingdom, full, his own state, his own waits. Whatever is of the leader (a duel, a war fight, an entry waiting at the guard, too many asks) is one answer: **"try again later"**.
- The client turns the button off by what it knows (his level, his party, his open ask, the free places). The server checks everything when he asks.

**Accepting.** Everything is checked again **in the same step of the tick**, except `WhyNot`, where only `Gone` counts: joining a party moves no items. The party is made by the code of the invitation, taken out of `PartyInviteAnswerHandler` into one function that both call. The packets of the party go out as today, so members
with the original client notice no difference.

**No accept while the party's entry waits at the guard.** Whoever joins then was never asked. The consent step (DG-03c, not merged) has this hole for a normal invitation too: it checks again everybody who was asked, but takes in **all** the members of that moment. To fix there: a member who was not asked cancels the entry.

**Ends**
- **A listing:** stopped by the leader; the leader leaves, joins another party, or it is disbanded; he goes into a copy or an arena; he blocks requests to join; he is out of the world for 60 s; its **30 minutes**. Asks that nobody answers do not end it: others could end it with them. The death of the boss ends nothing: the server would be telling.
- A **full** party leaves the list and its other asks end; the leader reads where to go: the guard and his map, or the map of the boss. If somebody leaves, it is in the list again.
- **An ask:** answered, withdrawn, 60 s, the listing is full or ended, or the asker joins a party, lists one or enters a copy. If he changes map it waits; accepting him in that moment answers "not here now". It also ends when a war hides the listing from him.

**Wars.** While a guild war runs, the listing of a **boss** is not shown to members of a guild at war with the guild of one of its online members, nor counted for them; asking by number answers "not found". Dungeons are shown: the copy is closed to others.

| Limit, **by account** | Value | Ends by itself |
|---|---|---|
| Open asks | 1 | 60 s |
| New asks | 5 a minute | 1 min |
| Asking the same leader's account again, after a refusal or no answer | 5 min | 5 min |
| Listing again after ending one | 30 s | 30 s |
| Requests of the window (`Get`) | 60 a minute | 1 min |
| **By listing:** open asks | 8 | with it |

They are kept by `PartyFinder` with the server's clock, not on the player: a new login, another character or another map does not clear them.

| Table | At most | When it is full |
|---|---:|---|
| Listings, each with up to 8 asks | 1,000 | "try again later" |
| Accounts with a limit running | 10,000 | the same |
| Pairs of accounts (who asked, leader) | 20,000 | the same |
| Ready pages, by kingdom, target and guild at war | those of the listings that exist | they go with them |

What ended is removed once a minute, or before if a table is full. Nothing that still runs is thrown away to make room. If a cache of the drops comes later (section 5), it has a limit too. Only `Enabled` is a setting. The newest listing comes first.

## 4. Abuse and privacy

| Attempt | Answer |
|---|---|
| Asking everybody, bots | the limits above, by account, and those of the packets |
| Listing on and off, to be first or to fill the members' chat | 30 s between two; one line a minute for each member |
| Ending or finding out about somebody else's listing | asks never end it; the leader's state is "try again later" |
| A new login or character to clear a limit | the limits are of the account |
| A guild at war looking for its enemy at a boss | does not see the listing. A character outside the guild does: it is reduced, not solved |
| A leader who takes people and leaves | the prize is each one's own (DG-07), so there is nothing to steal, and his name is known |
| Joining a party to escape a fight | duels and guild war fights are refused, on asking and on accepting |
| Invented numbers in a packet | listings and asks have **random** 32-bit numbers (`RandomNumberGenerator`), never a counter: they do not tell how many the other kingdoms have. One of another kingdom answers the same as one that does not exist |

**What is public, and to whom.** While a party is listed, the players of **its own kingdom**, and nobody else, can see the **name, class and level of its online members**, without the names of who hid it. So a name in the list says that the player is online. For a boss it also says on which map they mean to be. "+N offline" has no names and does not tell offline from hidden. Nothing else goes out: no position,
equipment, life or guild. Not listed, nothing. The leader sees the name, class and level of who asks.

**Logged** (ids, never names): listed, ended with the reason, accepted. Asks and refusals are only counters. Nothing goes to the database.

## 5. The drops

**Which monsters.** For a boss, itself alone. For a dungeon, those of its file (DG-05): `spawn`, the groups of `waves` and `thresholds`, opened by the group tables, without those in `noDrops`. The prize (DG-07) gives its rows from `prize.items`, with `oneIn`; no level changes it.

**Which number.** The chance per kill at **this** player's level: what `DropProvider.CalculateDropPercentages` does with the level difference (the table of the bosses or the other) and `Game:Rates:Item`, then the function of each table (`TableChance`, `KillGroupChance`, `MetinChance`).
The wiki tool already does this for a player at the level of the monster, in `WikiExport.Drops`, private to it. **It moves next to `DropProvider`, with the player's level as an argument, and the wiki, the window and the kill share it.** The personal bonuses, premium, events and the rare lucky kills are not in it, and a fixed line says so.

**When.** The list of rows of each target (who drops what, by which rule) is made at the start. The chances are worked out when the tab opens: arithmetic over some 150 rows at most, in memory, and sent each time. The level is the character's, never a field of the packet.

**Later, if PF-06 measures a cost:** ready packets by target and level, with a limit, and a version of the rows so that the client keeps what it has. The bytes of the version are in the packets, at 0.

**What the player sees.** The prize, the bosses, then the others: each item with the monster that gives it and the chance, as a percentage and below 1 % also as "1 in N kills". Marks: *one of these* (`oneOf`), *from level N* (`fromLevel`). The common drops of any monster are not listed, and a line says it: they are the same everywhere and would hide the rest.

**Size.** 18 bytes a row, 200 rows in a packet (3,616 bytes). A boss with 20 rows: 376 bytes. A dungeon with 13 monsters of 12 rows, 156 rows: **2.8 KB** each time the tab opens. At most 8 packets (1,600 rows); a target with more is cut from the end, with a warning at the start.

## 6. The packets

The repo has no negotiation of what a client knows, only of the cipher. What exists is the way of the market window ([player-market.md](../economy/player-market.md)): headers from 0xE0 to 0xEF, that the original client uses in neither direction, a request number, one answer to every request. Same here, with these rules:

- **The server sends these packets only on a connection that already sent one of them.** The original client never does, so it never gets one.
- The handlers are always registered. Switched off, they answer "closed": an unknown header would close the connection. So the server with the packets goes out before the client with the window.
- 0xE0 to 0xE4 are the market's (its branch); 0xE5 to 0xE7 stay free for it. 0xED is the quest panel's (`docs/design/quests/README.md`); 0xEF is the notice frame of our client (`docs/design/client/client-packets.md`), 0xEE is the quest window's page (`QuestPage`); a test of `docs/project/security-e2e-matrix.md` uses 0xF0 as a header the server does not know. No packet of the original changes.

| Header | Client to server, with the sequence byte | Fields | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderGet` | request u32, kind u8 (0 open, 1 parties, 2 drops, 3 my party), target u16, page u8 | 10 |
| 0xE9 | `PartyFinderAct` | request u32, kind u8 (0 list, 1 stop, 2 ask, 3 withdraw, 4 accept, 5 refuse, 6 hide my name, 7 show it), number u32 (listing or ask), target u16 | 13 |

| Header | Server to client | Fields (`size` is a u16 with the whole packet) | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderReply` | request u32 (0: my ask ended), code u16, ok u8, number u32 | 12 |
| 0xE9 | `PartyFinderTargets` | size, request u32, part u8, parts u8; each: number u16, **kind u8** (1 dungeon, 2 boss), id 33 (of the dungeon, or the name of the map), monster u32 (0: none), difficulty u8 (0, later), levels 2 x u8, players 2 x u8, comes back after 2 x u32 (s, 0: does not apply), parties u8, version of the drops u32 (0, later), state u8, may enter in u16 (s) | 9 + 61 each, 60 a packet |
| 0xEA | `PartyFinderParties` | size, request u32, target u16, page u8, pages u8; each: number u32, offline u8, members 8 x (name 25, empty if hidden; class u8, level u8; class and level 0: no line), the leader first | 11 + 221 each, 10 a page |
| 0xEB | `PartyFinderDrops` | size, request u32, target u16, version u32 (0, later), my level u8, part u8, parts u8; each: monster u32 (0: the prize), item u32, count u32, chance u32 (millionths of 1 %), rule u8, from level u8 | 16 + 18 each |
| 0xEC | `PartyFinderMine` | size, request u32, listing u32 (0: not listed), target u16, my own ask u32 (the listing, 0: none); each: kind u8 (0 leader, 1 member, 2 asks to join, 3 member with the name hidden), number u32, name 25, class u8, level u8 | 17 + 32 each |

- **A new category is a new kind, not a new packet.** A client that does not know a kind shows the entry with the others, by its monster or its `id`, and everything else works.
- A map whose name has more than 32 characters has no bosses in the catalogue, with a warning at the start. That the client finds its maps by that name is to confirm in PF-03.
- **State**, for who asks: 0 open to me (always, for a boss), 1 I am too low, 2 it is below me, 3 not yet: the level is right but he has to wait, for the time between two entries or after a refusal at the guard (`may enter in`), or has a prize to collect (0 s). A day with no prizes left does not close it: entering is free.
- **Open** is answered by `Targets` and `Mine`; the others by theirs; an **act** by a `Reply`, and by `Mine` when something changed. The server sends two things without a question, both with request 0: a `Reply` to who asked, when his ask ended, and why; and `Mine` to the leader and to who asked, when an ask comes, is taken back, lapses, is accepted or is refused (joined: one every 250 ms for each player at most, and none when it would say the same as the last).
- A member who does not lead gets `Mine` with the listing and the members, without the asks. The members are the online ones, as in the list; in his own party everybody sees the names.
- The window asks for the tab in view every 10 s, except the drops. **Who has a listing or an open ask** asks for `Mine` every 10 s with the window closed too: the server tells him at once by itself, and the ask is the way back when that packet was lost or came before a login. The server keeps no list of open windows.
- The target number is good for one connection. The client has the texts of each dungeon `id`: its name, and the guard and his map.
- `code` is a closed list, like `MarketCode`: below 100 done, 100 closed, then one for each refusal. Numbers are never reused.
- **The pages are ready:** a page is built when it is asked for the first time after a change of its listings (a member, a level, online, a name, a war), and then the same bytes go to everybody of that kingdom. It has nothing of who looks. No request builds anything twice.
- **Limits by connection:** 0xE8 5 a second, 0xE9 3 a second, on top of those by account.
- **Invalid packets:** a kind, target or page that does not exist, the number of another leader or kingdom, a field that means nothing in that state. Refused with a code, nothing changes, and it **counts on the abuse counter of the connection**, as a dropped packet does (`DroppedToKick`: above it the connection closes, and it is in the log). A refusal by the rules does not count. An honest late click (an ask that just ended) counts one, and the counter goes down with time.

| One window | Bytes |
|---|---:|
| Opened the first time: 10 dungeons and 50 bosses, my party (none), a full page, the drops of a dungeon | 3,669 + 17 + 2,221 + 2,824 = 8.7 KB |
| Opened again, on the parties | 5.9 KB |
| Left open, every 10 s | 10 up; at most 2,221 down on the parties, 529 on my party |
| 100 windows open, full pages | 22 KB a second |

The names are 200 of the 221 bytes of a party.

## 7. Several channels, later

A party lives in one process, and a change of channel leaves it (decided for the channels). So nothing is asked or accepted across channels. Only the **list** is shared: each channel writes its listings in the shared cache, in the background, every 5 s and with an end of 15 s; the others read it off the tick and
show the lines with the channel. Asking one of those answers "change to channel N first". The entry of `Parties` then gains a channel byte, and the limits by account become counters in the cache, with the same ends. **What is read from the cache is checked like a packet** (sizes, kingdom, class, level, end); a line that fails is left out and logged. It carries the guilds of the members, for the wars, and those never go to a client.

## 8. The pieces, in the order to build

Each is one PR and changes nothing for a player while `Enabled` is false.

**PF-04. One function for the chances** (S, gameplay-engineer). **First**: it needs nothing, and the wiki uses it too. Accepted when the wiki export of the same data is the same byte for byte, and, for each rule and for a player 10 levels below, equal and 10 above the monster, the number is the one the kill draws against.

**PF-01. Listings and asks** (M, gameplay-engineer). Needs nothing for the bosses; the dungeons need DG-03b, and DG-03c with its fix. The catalogue, `PartyFinder`, its limits and ends, the shared way into a party, `Activity.FindParty`. No packet yet.

| Test | Expected |
|---|---|
| each refusal of section 3, on listing, asking and accepting | that reason, and nothing changed |
| the catalogue: a boss alone, one inside a group, one on two maps, a metin, a boss with no spawn | in; in; two entries; not in; not in |
| a boss 40 levels above who lists; an asker 31 levels from the leader | listed; refused, as an invitation |
| the boss is alive, dead, back | the same bytes |
| alone, lists and accepts until the target's most; then one leaves | a party; full, out of the list; in it again |
| each end of a listing and of an ask, with a false clock (59 s and 61 s; 29:59 and 30:01; 20 asks unanswered) | as in section 3 |
| listing with members; one offline, one hides his name, one comes back; it ends | "+1 offline"; class and level only; his line; each one told, at most once a minute |
| a war begins and ends between the guilds of a member and of who looks | the boss's listing goes, with his ask, and comes back; a dungeon's stays |
| a second ask; one after withdrawing | refused; taken |
| accept while the entry waits; a normal invitation accepted in that moment | refused; the entry is cancelled |

**PF-02. The packets** (M, protocol-engineer with gameplay-engineer). Needs PF-01.

| Test | Expected |
|---|---|
| bytes of each packet, with 0 and the most entries | sizes of section 6, none above 4,096 |
| E2E: two bots on **different maps**; one lists, one asks, is accepted; both walk to the guard | the party packets of today, nobody moved; then the question, Enter, the same copy, and the listing is gone |
| E2E: the same for a boss | a party; who leads reads the map; nobody moved |
| headless client: an entry of a kind it does not know | read like the others |
| E2E: a bot of the original protocol in the listed party, and one just playing | the first reads the line of chat; **not one** packet 0xE8 to 0xEC to either |
| E2E: a level outside the dungeon's asks all the same | refused, with the reason |
| a bot of another kingdom; the switch off | an empty list, and "not found" by number; "closed", still connected |
| the leader changes map; quits | the listing stays; ends after 60 s |

**PF-03. The window** (M, client-engineer and art-director). Needs PF-02. The targets by category, and three tabs: parties, drops, my party. Accepted when two real clients make a party from different maps and enter, and the original client plays a whole session next to them with nothing new on screen but the line of chat.

**PF-05. The drops of a target** (S, gameplay-engineer; the tab by client-engineer). Needs PF-02 and PF-04. The bosses need nothing else; the monsters of a dungeon need DG-05, and its prize DG-07.

| Test | Expected |
|---|---|
| a file with a spawn, a wave, a threshold and a `noDrops` | the monsters of the first three, each once |
| E2E: two bots of different levels, the same boss | each the chance of its level |
| E2E: after a new level; a rate of 200 | the chance of the new level; twice the chance |
| 201 rows; 1,601 | two parts; eight, and a warning at the start |
| asked by 50 players in one tick | no file read; the time is measured, for the decision on the cache |

**The smallest useful version is PF-04, PF-01, PF-02, PF-03 and PF-05 for the bosses alone:** find people, see the drops, go. It waits for no dungeon; each one enters the catalogue with its file.

**PF-06. Attempts** (S to M, security-engineer with qa-automation). Needs PF-02; before `Enabled` is true.

**Two limits of the security review of PF-01 must be in `main`, with their tests, before `Enabled` may be true:** one live listing for each account, whatever the character or the party (`AlreadyListed`); and the purge of a full table at most once a second (`PartyFinder.FullPurges`, so a flood of requests against a full table scans it once, not for each request). PF-06 repeats both against 50 accounts and a table kept full.

**A third point, from the review of the tick (rule 5):** the finder works in slices. A round starts once a second and each tick looks at `PartyFinder.PerTick` (25) listings and asks, from a cursor, over buffers that stay; `Look` makes no list, sort or array when nothing changed; the first `GetService` that finds no finder is not asked again. Measured with 200 listings of 8 members (1,600 members, a `WhyNot` for each): 8 ticks of at most 25 listings (200 members) each, and 0 bytes allocated in a whole round (test `AFullSecondWithTwoHundredListingsOfEight_...`). What still allocates: a change in a party (one array for its lines), the end of a listing, and a purge once a minute. The drops of a boss are kept ready for the last 64 target, level and class (one worked out: about 0.1 ms and 90 KB for 150 rows; ready: about 1 us). This must be in `main` before `Enabled` may be true.

**A fourth and a fifth point, from the security review of PF-02:** (4) the clicks of an honest player that come late are no abuse: an accept or refuse of an ask that just ended or was withdrawn, a withdraw after the ask ended, a page past the end of a list that got shorter (up to the page of 1,000 listings) all answer "gone". The finder keeps the numbers of ended asks for a minute, like those of listings, bounded by the same limit and removed by the same purge; after a minute the number is one that never was and counts. (5) The E2E of the late clicks and of the burst of invalid packets run with the default limits of each header (`PartyFinderLimitsTests`), not only with the limits off.

**What PF-06 has now (code of the server only):** in `PartyFinderTests`: each state that refuses, for listing and asking; a new login or another character against the list wait, the open ask and the wait between two accounts; the table of accounts full and room again after its time; 1,000 numbers of the real generator in two kingdoms (never repeated, no order, no counting); a listing on and off for ten minutes (at most 10 lines for each member); the same page for 200 windows (one list, no allocation); the late clicks. In the E2E: a packet before the game, a dead player and one with a window open (`EveryState_ThatRefuses_ListsNothingAsync`), the late clicks and the burst with the default limits.

**What is left before `Enabled` may be true in a realm** (needs load, other systems or a person): (a) done: 1,000 listings and 200 windows open cost 0.008 ms a tick on average, of 0.05 ([numbers](../../reports/reference-benchmarks.md)); the tab of the drops was not in it; (b) 50 real accounts on one leader and 50 asking with no answer, at E2E scale; (c) the states "travelling" and "in a copy" and the hiding by the staff against the real server (the finder reads them as "not in the world" or "in a place"; only the code of the core is tested); (d) the box "block requests to join a party" of the options window is the `PartyRequest` bit of the block mode the client sets with `/setblockmode` (saved with the character): `PlayerEntity.RefusesParty` reads it, tested in the E2E `TheBlockBoxOfTheOptionsWindow_StopsListingsAsync`; "in a war fight" is a duel or the war flag until the war has its own state; (e) the review of this branch by the code-reviewer and the security-engineer, and PF-03 (the window) before a client may ask.

| Test | Expected |
|---|---|
| each packet in each state (dead, trading, in a copy, travelling, character screen); bursts; 50 accounts on one leader | refused, nothing changed |
| a bot in each kingdom reads all the lists, with members offline, hidden by a skill, hidden by the staff, with the name hidden | only its kingdom; no name of these; offline and hidden look the same |
| asking a leader in a duel, in a war fight, with an entry waiting, with 8 asks | the same bytes in all four |
| 50 accounts ask and nobody answers | the listing stays |
| a new login, another character, another map, against **every** limit | still running; over when its time is over |
| each table full; a day of listings and asks with a false clock | the answer of section 3; afterwards, empty tables and the memory of the start |
| 10,000 numbers of listings; those of two kingdoms | none repeated while alive, no order |
| invalid packets of each kind, 51 in a burst; an honest late click | the connection closes and it is logged; nothing happens |
| a listing on and off for 10 minutes | at most 10 lines for each member |
| the same page asked by 200 windows without a change | built once, no allocation for each request beyond the send |
| 1,000 listings and 200 windows open (measured with qa-performance) | less than 0.05 ms a tick on average |

**PF-07. Other channels** (M, server-core-engineer). Needs C3 and C4 of the channels. E2E: a listing of channel 2 seen on channel 1 within 10 s, asking refused with the channel to go to, and gone 15 s after channel 2 stops. The tests of PF-06 again on the shared list, and lines written by hand in the cache (too long, another kingdom, no end): left out.

No question is open for the owner.

## PF-02 as built

- Packets in `Packets/Game/Finder` (`Pallasite.API.Packets.Finder`); sizes as in section 6. They have no struct in the original client (no TPacketCG/TPacketGC). `part` and `page` count from 0.
- `PartyFinderHandler` answers both client packets; `FinderPackets` builds the answers. A connection that never sent one is never sent one (`GameConnection.UsesPartyFinder`); sent unasked, with request 0: the `Reply` when an ask ended (`FinderHost.AskEnded`) and `Mine` when an ask changed (`FinderHost.Mine`).
- **A refusal is the code only.** `Reply` has no field for a name: the window says which rule failed, never whom (`FinderResult.Name` stays for the logs). Whatever is of the leader is already one answer ("try again later"), and the reasons about a member of the asker's own party need no name for the asker to know.
- Invalid packets (a kind, target or page that does not exist: `NotFound`, `NoTarget`, `BadRequest`) count on the abuse counter of the connection: `GameConnection.CountInvalidPacket`, the one a dropped packet feeds (`PacketLimits.DroppedToKick`, `PlayerEntity.AddDroppedPacketAbuse`). `Gone` and the refusals by the rules do not. E2E: 120 invalid acts close the connection; 120 clicks on a listing that ended do not.
- Header limits of the connection: 0xE8 5 a second, 0xE9 3 a second (`PacketLimitOptions.Headers`).
- `Act` with kind refuse and number 0 refuses every ask. `Drops` answers from `PartyFinder.DropsOf` (PF-05): one packet for each part, or a reply with the code.

## PF-03: a page for who builds the window

What the window sends, when, and what each answer means to a player. Packets and fields are in section 6; every request has a number of the client's own (u32, not 0: 0 is the server's, for an ask that ended), and the answer carries it back.

**1. Opening the window.** Send `Get` kind 0 (open). The answer is `Targets` (in parts, until `part + 1 == parts`) and `Mine`. If the answer is a `Reply` with code 100, the finder is off in this realm: hide the button, ask nothing more. Draw the targets by `kind` (1 dungeon, 2 boss), grouped as the design says, with `parties` as the number on the button (a count of parties looking, not of players).

**2. The parties of a target.** When the player picks a target, send `Get` kind 1 (parties), that target, page 0. The answer is one `Parties` with `pages`; send page 1, 2, ... only if the player turns the page. While this tab is in view, ask the page in view again **every 10 seconds**; stop when the tab changes or the window closes. A `Reply` with code 102 to a page means the list got shorter: go back to page 0. Never send a page number above `pages - 1` that the last answer gave, nor a target that `Targets` did not list: the server counts it as abuse, and 50 of them close the connection.

**3. The drops of a target.** Send `Get` kind 2 (drops) when the player opens the drops tab of a boss or a dungeon, **once**: it is not refreshed every 10 seconds. The answer is `Drops` in `parts` packets (part 0 to `parts - 1`; one empty part if there is nothing to show); the chance is in millionths of 1 % (1,000,000 is 1 %: divide by 1,000,000 for a percent), and it is the chance **at the level the packet says** (the player's own). Ask again only after the player's level changes. Rule 0: each drops by itself; 1: one of the group; 2: from the level in `from level` on. A dungeon target answers the same way: its prize first (monster 0: each item with its chance, `1 / oneIn`), then the rows of the monsters of its file, each once, and of the waves only when they leave what they carry; those in `noDrops` have none. Code 106 is for a number that is no target, and counts as abuse.

**4. My party.** `Mine` comes with the open. A player who has a listing or an open ask sends `Get` kind 3 every **10 seconds even with the window closed**, to see who asks (leader) or who joined; one who has neither asks nothing. Stop when `Mine` says listing 0 and own ask 0.

**5. What the player does** (each is one `Act`, answered by one `Reply` with the same request, and by a new `Mine` when it worked; disable the button until the answer):

| Button | `Act` kind | `number` / `target` |
|---|---|---|
| Procurar membros | 0 list | target |
| Parar | 1 stop | |
| Pedir para entrar | 2 ask | the number of the party in `Parties` |
| Cancelar pedido | 3 withdraw | |
| Aceitar | 4 accept | the number of the ask in `Mine` |
| Recusar / Recusar todos | 5 refuse | the number of the ask; 0 for all |
| Esconder / mostrar o meu nome | 6 / 7 | |

**6. What the server tells without being asked.** Two things, both with request 0. `Mine`, when an ask of the player or for his listing came, went or was answered: take it as news and draw it, it is no answer to a question of the client; keep asking every 10 seconds as before, a lost one is not sent again. And a `Reply`, when the player's own ask ended, with the reason (codes 130, 131, 109, 102 below). Show it as a line and clear the ask in the window.

**7. How often.** At most 5 `Get` and 3 `Act` a second on one connection, and 60 `Get` a minute for an account. The 10-second refresh of one tab is far below that. A `Reply` with code 103 to a `Get` means "too fast": wait a minute before asking again.

**8. What each code means to a player, in one sentence.** (0 is done.)

| Code | Sentence |
|---:|---|
| 100 | The finder is off on this server. |
| 101 | That party or request does not exist. |
| 102 | That ended a moment ago. |
| 103 | Try again in a moment. |
| 104 | You are already in a party. |
| 105 | Only the leader of the party can do that. |
| 106 | That place is not in the list. |
| 107 | You or a member is inside a copy of a dungeon or an arena. |
| 108 | You or a member is outside the levels of that place. |
| 109 | The party is full. |
| 110 | Your options block requests to join a party. |
| 111 | Close the window you have open (trade, shop, storage, dialog) and try again. |
| 112 | You cannot do that while fighting in a duel or a war. |
| 113 | Your account already has a party looking for members. |
| 114 | Wait a few seconds before you list a party again. |
| 115 | You already have a request waiting. |
| 116 | You asked too many times; try again in a minute. |
| 117 | That leader answered you a moment ago; try again in a few minutes. |
| 118 | You have your own listing. |
| 119 | The level gap with that party is too big. |
| 120 | That party is on another map. |
| 121 | You do not have a party looking for members. |
| 122 | That party is of another kingdom. |
| 123 | That player cannot join now. |
| 124 | The window sent something wrong (a client fault: do not show it, log it). |
| 130 | The leader refused your request. |
| 131 | Nobody answered your request. |
| 132 | You withdrew your request. |

The server does not send 120, 122 and 132 today; the numbers stay taken.

**9. What the window must not do.** Send a number, kind, target or page it was not given; send the same request twice in a burst (a double click is one act: disable the button); ask more than the rates above; keep asking after code 100; show a name that the server did not send (hidden names come as empty). It never learns who is offline or hidden: both are the same "offline" number.
