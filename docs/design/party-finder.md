# Party finder: a window to look for a party for a dungeon or a boss (PF-01 to PF-07)

Author: `game-designer`, 22 Dec 2026. State: **proposal for the tech-lead**. Nothing here is built. It rests on [instances.md](instances.md) (the dungeons),
[why-not-now.md](why-not-now.md) and the parties as they are in `main` (`f444516d8`).

**For the player:** open the window, pick a dungeon or a boss, see what it drops at your level and which parties look for people: who is in them, their class and level. Ask one to take you, or
list your own party and choose who comes. Then everybody walks there, as always.

**Decided**
- Simple and useful (the owner). A listing is a party, its **target** and its members (name, class, level, who leads), **on or off**. No notes, no wanted classes, no level or places set by the leader.
- Two kinds of target: a **dungeon** (each difficulty is an entry of its own) or a **boss of a map**. A dungeon filters by its own level and size, a boss only by what a party already asks. No parties to hunt on a map.
- One open request for each player. The leader accepts or refuses each one.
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
| Difficulty | a new optional field of the file, `difficulty` (0 none, 1 normal, 2 hard...) | 0 |

- A harder version of a dungeon is another file with another `id`. Today two files cannot share a guard, so it needs a guard of its own, or that rule changes with the first dungeon that has two.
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

**The members are told.** Their names become public, so each one reads "your party is listed for ..." when it starts, when he joins a listed party and when he comes back online, and again when it ends. It is a line of chat, so members with the original client read it too. In our client the
window shows it as long as it is on. Who does not want it speaks to the leader or leaves the party.

**Asking.** Rules 2 (for himself) and 5, plus: no party, no listing of his own, no other open ask, `CheckJoin` with the leader, room, and, for a dungeon, no prize waiting at the guard (DG-07: he could not enter). The server sends the reason with each line of the list, so the button is off and says why; asking checks it all again.

**Accepting.** Everything is checked again **in the same step of the tick**, except `WhyNot`, where only `Gone` counts: joining a party moves no items. The party is made by the code of the invitation, taken out of `PartyInviteAnswerHandler` into one function that both call. The packets of the party go out as today, so members
with the original client notice no difference.

**No accept while the party's entry waits at the guard.** Whoever joins then was never asked. The consent step (DG-03c, not merged) has this hole for a normal invitation too: it checks again everybody who was asked, but takes in **all** the members of that moment. To fix there: a member who was not asked cancels the entry.

**Ends**
- **A listing:** stopped by the leader; the leader leaves, joins another party, or it is disbanded; he goes into a copy or an arena; he blocks requests to join; he is out of the world for 60 s; **3 asks in a row that nobody answered** (he is not there). The death of the boss ends nothing: the server would be telling.
- A **full** party leaves the list and its other asks end; the leader reads where to go: the guard and his map, or the map of the boss. If somebody leaves, it is in the list again.
- **An ask:** answered, withdrawn, 60 s, the listing is full or ended, or the asker joins a party, lists one or enters a copy. If he changes map it waits; accepting him in that moment answers "not here now".

| Limit | Value |
|---|---|
| Listings of one party; open asks of one player | 1; 1 |
| Open asks on one listing | 8; more read "try again in a moment" |
| Same asker, same leader, after a refusal or no answer | 5 min |
| New asks of one account | 5 a minute |
| Wait to list again after ending one | 30 s |

Only `Enabled` is a setting. The newest listing comes first.

## 4. Abuse and privacy

| Attempt | Answer |
|---|---|
| Asking everybody, bots | the limits above, by account, and those of the packets |
| Listing on and off, to be first or to fill the members' chat | 30 s between two |
| A leader who takes people and leaves | the prize is each one's own (DG-07), so there is nothing to steal, and his name is known |
| Joining a party to escape a fight | duels and guild war fights are refused, on asking and on accepting |
| Invented numbers in a packet | a listing of another kingdom answers the same as one that does not exist |

**What is public, and to whom.** While a party is listed, the players of **its own kingdom**, and nobody else, can see the **name, class and level of all its members**, not only of the leader who chose it. That is why each member reads a line when it is listed. It also says who is probably online: a rival guild of the same kingdom can read it. For a boss it also says on which map they mean to be. Nothing else goes out: no
position, equipment, life or guild, nor who is offline. Not listed, nothing. The leader sees the name, class and level of who asks.

**Logged** (ids, never names): listed, ended with the reason, accepted. Asks and refusals are only counters. Nothing goes to the database.

## 5. The drops

**Which monsters.** For a boss, itself alone. For a dungeon, those of its file (DG-05): `spawn`, the groups of `waves` and `thresholds`, opened by the group tables, without those in `noDrops`. The prize (DG-07) gives its rows from `prize.items`, with `oneIn`; no level changes it.

**Which number.** The chance per kill at **this** player's level: what `DropProvider.CalculateDropPercentages` does with the level difference (the table of the bosses or the other) and `Game:Rates:Item`, then the function of each table (`TableChance`, `KillGroupChance`, `MetinChance`).
The wiki tool already does this for a player at the level of the monster, in `WikiExport.Drops`, private to it. **It moves next to `DropProvider`, with the player's level as an argument, and the wiki, the window and the kill share it.** The personal bonuses, premium, events and the rare lucky kills are not in it, and a fixed line says so.

**When.** At the start: the list of rows of each target (who drops what, by which rule) and its **version**, the first 4 bytes of the SHA-256 of the rows, the rates and the level tables. The first time somebody of a level asks, the chances are worked out from that list, in memory, and the ready packets are kept for that target and level: arithmetic over some 150 rows at most, once.
Tables and rates only change with a restart. The client keeps what it got by target, level and version. The level is the character's, never a field of the packet.

**What the player sees.** The prize, the bosses, then the others: each item with the monster that gives it and the chance, as a percentage and below 1 % also as "1 in N kills". Marks: *one of these* (`oneOf`), *from level N* (`fromLevel`). The common drops of any monster are not listed, and a line says it: they are the same everywhere and would hide the rest.

**Size.** 18 bytes a row, 200 rows in a packet (3,616 bytes). A boss with 20 rows: 376 bytes. A dungeon with 13 monsters of 12 rows, 156 rows: **2.8 KB, once**. At most 8 packets (1,600 rows); a target with more is cut from the end, with a warning at the start.

## 6. The packets

The repo has no negotiation of what a client knows, only of the cipher. What exists is the way of the market window ([player-market.md](player-market.md)): headers from 0xE0 to 0xEF, that the original client uses in neither direction, a request number, one answer to every request. Same here, with one more rule because this window also gets news:

- **The server sends these packets only on a connection that already sent one of them.** The original client never does, so it never gets one.
- The handlers are always registered. Switched off, they answer "closed": an unknown header would close the connection. So the server with the packets goes out before the client with the window.
- 0xE0 to 0xE4 are the market's (its branch); 0xE5 to 0xE7 stay free for it. No packet of the original changes.

| Header | Client to server, with the sequence byte | Fields | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderGet` | request u32, kind u8 (0 open, 1 parties, 2 drops, 3 my party), target u16, page u8 | 10 |
| 0xE9 | `PartyFinderAct` | request u32, kind u8 (0 list, 1 stop, 2 ask, 3 withdraw, 4 accept, 5 refuse), number u32 (listing or ask), target u16 | 13 |

| Header | Server to client | Fields (`size` is a u16 with the whole packet) | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderReply` | request u32 (0: news), code u16, ok u8, number u32 | 12 |
| 0xE9 | `PartyFinderTargets` | size, request u32, part u8, parts u8; each: number u16, **kind u8** (1 dungeon, 2 boss), id 33 (of the dungeon, or the name of the map), monster u32 (0: none), difficulty u8, levels 2 x u8, players 2 x u8, comes back after 2 x u32 (s, 0: does not apply), parties u8, version of the drops u32 (0: none), state u8, may enter in u16 (s) | 9 + 61 each, 60 a packet |
| 0xEA | `PartyFinderParties` | size, request u32, target u16, page u8, pages u8; each: number u32, why not u8 (0: I may ask), members 8 x (name 25, class u8, level u8), the leader first | 11 + 221 each, 10 a page |
| 0xEB | `PartyFinderDrops` | size, request u32, target u16, version u32, my level u8, part u8, parts u8; each: monster u32 (0: the prize), item u32, count u32, chance u32 (millionths of 1 %), rule u8, from level u8 | 16 + 18 each |
| 0xEC | `PartyFinderMine` | size, request u32 (0: news), listing u32 (0: not listed), target u16, my own ask u32 (the listing, 0: none); each: kind u8 (0 leader, 1 member, 2 asks to join), number u32, name 25, class u8, level u8 | 17 + 32 each |

- **A new category is a new kind, not a new packet.** A client that does not know a kind shows the entry with the others, by its monster or its `id`, and everything else works.
- A map whose name has more than 32 characters has no bosses in the catalogue, with a warning at the start. That the client finds its maps by that name is to confirm in PF-03.
- **State**, for who asks: 0 open to me (always, for a boss), 1 I am too low, 2 it is below me, 3 not yet: the level is right but he has to wait, for the time between two entries or after a refusal at the guard (`may enter in`), or has a prize to collect (0 s). A day with no prizes left does not close it: entering is free.
- **Open** is answered by `Targets` and `Mine`; the others by theirs; an **act** by a `Reply`, and by `Mine` when something changed. News is a `Mine` to who has something new and, when an ask ended, a `Reply` with request 0 and why.
- A member who does not lead gets `Mine` with the listing and the members, without the asks. A member offline since before the listing has class and level 0 until he comes back.
- The window asks for the tab in view every 10 s, except the drops. The server keeps no list of open windows.
- The target number is good for one connection. The client has the texts of each dungeon `id`: its name, and the guard and his map.
- `code` and `why not` are one closed list, like `MarketCode`: below 100 done, 100 closed, then one for each refusal (`why not` is the code less 100). Numbers are never reused.
- **Limits:** 0xE8 5 a second, 0xE9 3 a second, on top of those by account. Kind, target and page are checked.

| One window | Bytes |
|---|---:|
| Opened the first time: 10 dungeons and 50 bosses, my party (none), a full page, the drops of a dungeon | 3,669 + 17 + 2,221 + 2,824 = 8.7 KB |
| Opened again | 5.9 KB |
| Left open, every 10 s | 10 up; at most 2,221 down on the parties, 529 on my party |
| 100 windows open, full pages | 22 KB a second |

The names are 200 of the 221 bytes of a party.

## 7. Several channels, later

A party lives in one process, and a change of channel leaves it (decided for the channels). So nothing is asked or accepted across channels. Only the **list** is shared: each channel writes its listings in the shared cache, in the background, every 5 s and with an end of 15 s; the others read it off the tick and
show the lines with the channel. Asking one of those answers "change to channel N first". The entry of `Parties` then gains a channel byte, and the limits by account become counters in the cache.

## 8. The pieces, in the order to build

Each is one PR and changes nothing for a player while `Enabled` is false.

**PF-04. One function for the chances** (S, gameplay-engineer). **First**: it needs nothing, and the wiki uses it too. Accepted when the wiki export of the same data is the same byte for byte, and, for each rule and for a player 10 levels below, equal and 10 above the monster, the number is the one the kill draws against.

**PF-01. Listings and asks** (M, gameplay-engineer). Needs nothing for the bosses; the dungeons need DG-03b, and DG-03c with its fix. The catalogue, `difficulty`, `PartyFinder`, its limits and ends, the shared way into a party, `Activity.FindParty`. No packet yet.

| Test | Expected |
|---|---|
| each refusal of section 3, on listing, asking and accepting | that reason, and nothing changed; the reason in the list is the one asking gives |
| the catalogue: a boss alone, one inside a group, one on two maps, a metin, a boss with no spawn | in; in; two entries; not in; not in |
| a boss 40 levels above who lists; an asker 31 levels from the leader | listed; refused, as an invitation |
| the boss is alive, dead, back | the same bytes |
| alone, lists and accepts until the target's most; then one leaves | a party; full, out of the list; in it again |
| each end of a listing and of an ask, with a false clock (59 s and 61 s, 3 unanswered) | as in section 3 |
| listing with members; one joins; one comes back online; it ends | each one told, once |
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
| E2E: opened twice; after a new level; a rate of 200 | asked once; asked again; twice the chance and another version |
| 201 rows; 1,601 | two parts; eight, and a warning at the start |
| asked by 50 players of one level | worked out once, no file read |

**The smallest useful version is PF-04, PF-01, PF-02, PF-03 and PF-05 for the bosses alone:** find people, see the drops, go. It waits for no dungeon; each one enters the catalogue with its file.

**PF-06. Attempts** (S, security-engineer with qa-automation). Needs PF-02; before `Enabled` is true. Each packet in each state (dead, trading, in a copy, travelling, character screen), numbers of others, bursts, 50 accounts on one leader. Accepted when no list grows without an end, and 1,000 listings with 200 windows open cost less than 0.05 ms a tick on average.

**PF-07. Other channels** (M, server-core-engineer). Needs C3 and C4 of the channels. E2E: a listing of channel 2 seen on channel 1 within 10 s, asking refused with the channel to go to, and gone 15 s after channel 2 stops.

No question is open for the owner.
