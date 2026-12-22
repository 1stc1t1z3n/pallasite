# Party finder: a window to look for a dungeon party (PF-01 to PF-07)

Author: `game-designer`, 22 Dec 2026. State: **proposal for the tech-lead**. Nothing here is built. It rests on [instances.md](instances.md) (the dungeons),
[why-not-now.md](why-not-now.md) and the parties as they are in `main` (`f444516d8`).

**For the player:** open the window, pick a dungeon, see who may enter, what it drops for you and which parties look for people, and ask one to take you. Or list
your own party and choose who comes. Then everybody walks to the guard, as always.

**In short**
- The window only **makes parties**. It takes nobody anywhere, and the members still answer Enter or Refuse at the guard.
- The leader accepts each one. A player asks one party at a time. No free text: one note of a fixed list.
- Only the player's own kingdom, because a party cannot mix kingdoms.
- The drop rates are the server's own, **at the level of who looks**, from the functions the kill uses. No file is read in the tick.
- Packets of ours, that the original client never gets. Listings live in memory: a restart ends them.

## 1. What a party is today (read in the code)

| Question | Today | Here |
|---|---|---|
| Kingdoms | `PartyRules.CheckJoin` refuses two kingdoms | same: other kingdoms' listings are not sent, nor counted |
| Levels | at most 30 between the leader and the guest | same, and the dungeon's own range as well |
| Size | 8, offline members counted. A party exists from 2 on | a player alone may list; the first one accepted makes the party |
| Distance | **none**: inviting and accepting look in the whole process, on any map. (The original client can only click on who it sees) | one may join from any map of the process |
| Leader leaves | the party is disbanded, nobody inherits it | the listing ends too |
| Logout | the member stays, as offline; a map change is a logout and a login | a listing outlives a map change (60 s) |
| Blocks | the option window has a bit for party invitations and one for requests to join; the invitation handler does not look at them yet. There is no list of blocked **persons** | the request bit is obeyed |

## 2. The rules

**Core, not a feature** (ADR-008): it needs `WhyNot`, the dungeons, the drop tables and the way into a party, and none is in the contract. One `PartyFinder` in
`Game.Server`, in the tick only, with no `await`. Switch: `Game:PartyFinder:Enabled`, **off** by default; the packets are then answered "closed".

### Listing
A player may list when **all** are true; the first that fails is the answer, with the name if it is a member's:
1. he has no party, or leads it; no entry of his party waits for answers at the guard;
2. the dungeon exists in this process; he and every online member are in its level range and have no place in a copy or an arena;
3. there is room: members below the smaller of 8 and the dungeon's `maxPlayers`;
4. his option window does not block requests to join (the text says how to change it);
5. `WhyNot(Activity.FindParty)` is null (a new activity with the full list: dead, trade, shop, storage, dialog...) and he is in no duel or guild war fight. Fighting **monsters** is allowed: people look for a party while they hunt.

He chooses the dungeon, the wanted classes (none marked: anybody), a lowest level inside the dungeon's range, and one note: none, first time, only who knows it, several runs, for the prize, for a quest. Listing again changes these
in the same listing and keeps who asked.

### Asking
Rules 2 (for himself) and 5, plus: no party, no listing of his own, **no other open ask**, a wanted class, the lowest level, `CheckJoin` with the leader, room, and no prize waiting at the guard (DG-07: he could not enter). The server
sends the reason with each line of the list, so the button is off and says why. Asking goes through the same function again: the button is only a courtesy.

### Accepting
The leader accepts or refuses one by one. On accept everything is checked again **in the same step of the tick**, except `WhyNot`, where only `Gone` counts (joining a party moves no items, so an open shop is no reason to lose the place), and the class
and lowest level, which the leader has before his eyes. The party is made by the code of the invitation, taken out of `PartyInviteAnswerHandler` into one function that both call. The packets of the party go out as today, so **members
with the original client notice no difference**.

**Full:** the listing leaves the list, the other asks end, and the leader's window shows the guard and his map. If somebody leaves, it is open again.

**No accept while the party's entry waits at the guard.** Whoever joins then was never asked. The consent step (DG-03c, not merged) has this hole for a normal invitation too: it checks again everybody who was asked, but takes in **all** the
members of that moment. To fix there: a member who was not asked cancels the entry.

### Limits and ends

| | Value | Why |
|---|---|---|
| Listings of one player, and of one party | 1 | |
| Life of a listing | 30 min; listing again starts over | old ones only waste time |
| Wait to list again after ending one | 30 s | no blinking to the top |
| Open asks of one player | **1** (decided) | |
| Life of an ask | 60 s; it may be withdrawn | with one at a time, waiting longer costs the player |
| Open asks on one listing | 8 | more read "try again in a moment" |
| Same asker, same leader, after a refusal or no answer | 5 min | |
| New asks of one account | 5 a minute | |
| Asks in a row that nobody answered | 3 end the listing | the leader is not there |
| Order of the list | the newest first; 20 a page | |

- **A listing ends:** stopped by the leader; its 30 minutes; the leader leaves, joins another party, or it is disbanded; he goes into a copy or an arena; he blocks requests to join; he is out of the world for 60 s (a map change is
  shorter; meanwhile it shows "travelling"). Who has an ask on it is told once.
- **An ask ends:** answered, withdrawn, its 60 s, the listing is full or ended, or the asker joins a party, lists one or enters a copy. If he changes map it waits; accepting him in that moment answers "not here now".

Only `Enabled` is a setting. The others are constants until a realm needs another number.

## 3. Abuse and privacy

| Attempt | Answer |
|---|---|
| Asking everybody, bots | one ask at a time, the limits above by account, and those of the packets (section 5) |
| A leader who takes people and leaves, or puts them out | if he disbands, or removes somebody who came by the window, within 10 min of the accept and before entering a dungeon, his **account** cannot list for 5 min. The prize is each one's own (DG-07), so there is nothing to steal by it |
| Listing to lure to an ambush | the listing has no place and no text; the meeting point is the guard, which everybody knows |
| Listing or asking to spy | only the own kingdom; no map, position, equipment, life or guild. Members other than the leader are a class and a level, **without names** |
| Following who is online | it shows only who chose to list. The leader's name is shown on purpose (question 3) |
| Joining a party to escape a fight | duels and guild war fights are refused, on asking and on accepting |
| Invented numbers in a packet | a listing of another kingdom answers the same as one that does not exist |

**The leader sees of who asks:** name, class, level, seconds left. All of it can be seen by standing next to the character.

**Logged** (ids, never names): listed and ended with the reason, accepted, disbanded or removed after an accept. Asks and refusals are only counters (`PartyFinder`, by result). Nothing goes to the database.

## 4. The drops

**Which monsters.** Those of the dungeon's file (DG-05): `spawn`, the groups of `waves` and `thresholds`, opened by the group tables, without those in `noDrops`. The bosses are the ones of rank boss or above. The prize (DG-07) gives its rows from `prize.items`, with `oneIn`; no level changes it.

**Which number.** The chance per kill for **this** player's level: what `DropProvider.CalculateDropPercentages` does with the level difference (the table of the bosses or the other) and `Game:Rates:Item`, then the function of each table (`TableChance`, `KillGroupChance`, `MetinChance`).
The wiki tool already does this for a player at the level of the monster, in `WikiExport.Drops`, private to it. **It moves next to `DropProvider`, with the player's level as an argument, and the wiki, the window and the kill share it.** The personal bonuses, premium, events and the
rare lucky kills are not in it, and a fixed line says so.

**When.** At the start: the list of rows of each dungeon (who drops what, by which rule) and its **version**, the first 4 bytes of the SHA-256 of the rows, the rates and the level tables. The first time somebody of a level asks, the chances are worked out from that list, in memory, and the ready packets are kept for that dungeon and level: arithmetic over some 150 rows, once.
Tables and rates only change with a restart. The client keeps what it got by dungeon, level and version, and asks again only for another one. The level is the character's, never a field of the packet.

**What the player sees.** By type and rarity, what his class can use first (the client knows type and class of an item; the rarity comes with S2-78, and is 0 until then). Each with the monster that gives it and the chance: a percentage, and below 1 % also "1 in N kills". Marks: *one of these* (`oneOf`), *from level N* (`fromLevel`). The common drops of
any monster are not listed, and a line says it: they are the same everywhere and would hide the rest.

**Size.** 19 bytes a row, 200 rows in a packet (3,815 bytes). Three bosses and ten monsters with 12 rows each are 156 rows: **3 KB, once**. At most 8 packets (1,600 rows); a dungeon with more is cut from the end, with a warning at the start.

## 5. The packets

The repo has no negotiation of what a client knows, only of the cipher. What exists is the way of the market window ([player-market.md](player-market.md)): headers from 0xE0 to 0xEF, that the original client uses in neither direction, a request number, one answer to every request. Same here, with one more rule because this window also gets news:

- **The server sends these packets only on a connection that already sent one of them.** The original client never does, so it never gets one.
- The handlers are always registered. Switched off, they answer "closed": an unknown header would close the connection. So the server with the packets goes out before the client with the window.
- 0xE0 to 0xE4 are the market's (its branch); 0xE5 to 0xE7 stay free for it. No packet of the original changes.

Client to server, with the sequence byte:

| Header | Packet | Fields | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderGet` | request u32, kind u8 (0 open, 1 parties, 2 drops, 3 my party), dungeon u8, page u8 | 9 |
| 0xE9 | `PartyFinderAct` | request u32, kind u8 (0 list, 1 stop, 2 ask, 3 withdraw, 4 accept, 5 refuse), target u32 (listing or ask), dungeon u8, note u8, classes u8 (bits), lowest level u8 | 15 |

Server to client. `size` is a u16 with the whole packet; class and level are a u8 each:

| Header | Packet | Fields | Bytes |
|---|---|---|---:|
| 0xE8 | `PartyFinderReply` | request u32 (0: news), code u16, ok u8, number u32 | 12 |
| 0xE9 | `PartyFinderDungeons` | size, request u32; each: number u8, id 29, guard u32, his place x and y u32, levels 2 x u8, players 2 x u8, time limit u16 (s), bosses 4 x u32, parties u8, version of the drops u32 (0: none), state u8, may enter in u16 (s), prizes left today u8 (255: no limit), new prizes in u32 (s) | 7 + 77 each |
| 0xEA | `PartyFinderParties` | size, request u32, dungeon u8, page u8, pages u8; each: number u32, leader 25, note u8, wanted classes u8, lowest level u8, members u8, most u8, minutes u8, state u8 (1 I asked, 2 travelling), why not u8 (0: I may ask), members 8 x (class, level) | 10 + 53 each |
| 0xEB | `PartyFinderDrops` | size, request u32, dungeon u8, version u32, my level u8, part u8, parts u8; each: monster u32 (0: the prize), item u32, count u32, chance u32 (millionths of 1 %), rule u8, from level u8, rarity u8 | 15 + 19 each |
| 0xEC | `PartyFinderMine` | size, request u32 (0: news), listing u32 (0: none), state u8 (listed, full, travelling), dungeon u8, note u8, classes u8, lowest level u8, listed for u16 (s), members u8, my own ask u32 (the listing), its seconds left u8; then the members and the asks, each: number u32, name 25, class, level, flags or seconds left u8 | 24 + 32 each |

- **State of a dungeon**, for who asks: 0 open to me, 1 I am too low, 2 it is below me, 3 not yet. *Not yet* is the wait between two entries of an account or after a refusal at the guard (`may enter in`), or a prize still to collect. A day without prizes left does not close it: entering is free, and the window shows when there are new ones.
- **Members' flags:** 1 leader, 2 offline, 4 near the guard. A member who does not lead gets no asks. The class and level of somebody offline since before the listing are 0.
- **Open** is answered by `Dungeons` and `Mine`; the others by theirs; an **act** by a `Reply`, and by `Mine` when something changed. News is a `Mine` to who has something new and, when an ask ended, a `Reply` with request 0 and why.
- The window asks for the tab in view every 10 s, except the drops. The server keeps no list of open windows. The client counts the seconds itself.
- **"3 of 8 are near the guard" is cheap, so it is in:** at each `Mine`, at most 8 looks in a table and a comparison of map and distance (3,000 units), no bytes more (a bit of the flags), nothing kept and nothing sent when people walk. It may be 10 s old. Only for the party itself; in the list it would tell strangers where people are.
- The dungeon number is good for one connection. The client has the texts of each `id`, and finds the guard's map from his place, as with a warp (to confirm in PF-03).
- `code` and `why not` are one closed list, like `MarketCode`: below 100 done, 100 closed, then one for each refusal (`why not` is the code less 100). Numbers are never reused.
- **Limits:** 0xE8 5 a second, 0xE9 3 a second, on top of those by account. Every field is checked: kind, dungeon, page, note, bits, level.

| One window | Bytes |
|---|---:|
| Opened the first time: 10 dungeons, my party (none), a full page, the drops of one | 777 + 24 + 1,070 + 2,979 = 4.9 KB |
| Opened again | 1.9 KB |
| Left open, every 10 s | 9 up; 1,070 down on a full page, at most 536 on my party |
| 100 windows open, full pages | 11 KB a second |

## 6. Several channels, later

A party lives in one process, and a change of channel leaves it (decided for the channels). So nothing is asked or accepted across channels. Only the **list** is shared: each channel writes a summary of its listings in the shared cache, in the background, every 5 s and with an end of 15 s; the others read it off the tick and
show the lines with the channel. Asking one of those answers "change to channel N first". The entry of `Parties` then gains a channel byte. The limits by account become counters in the cache.

## 7. The pieces

In this order. Each is one PR and changes nothing for a player while `Enabled` is false.

**PF-01. Listings and asks** (M, gameplay-engineer). Needs DG-03b, DG-03c with its fix. `PartyFinder`, its limits and ends, the shared way into a party, `Activity.FindParty`. No packet yet.

| Test | Expected |
|---|---|
| each refusal of section 2, on listing, asking and accepting | that reason, and nothing changed; the reason shown in the list is the one asking gives |
| alone, lists and accepts until the dungeon's most; then one leaves | a party; full, out of the list; open again |
| each end of a listing and of an ask, with a false clock (59 s and 61 s, 3 unanswered) | as in the tables |
| a second ask; one after withdrawing | refused; taken |
| who asked joins another party by an invitation, and the leader accepts in the same tick | one party; the leader is told |
| accept while the entry waits; a normal invitation accepted in that moment | refused; the entry is cancelled |
| a leader disbands 9 and 11 minutes after an accept | cannot list for 5 min; can |

**PF-02. The packets** (M, protocol-engineer with gameplay-engineer). Needs PF-01.

| Test | Expected |
|---|---|
| bytes of each packet, with 0 and the most entries | sizes of section 5, none above 4,096 |
| E2E: two bots on **different maps**; one lists, one asks, is accepted; both walk to the guard | the party packets of today, nobody moved; then the question, Enter, the same copy, and the listing is gone |
| E2E: a bot of the original protocol in the party, and one just playing | **not one** packet 0xE8 to 0xEC |
| E2E: a class that is not wanted asks all the same | refused, with the reason |
| a bot of another kingdom; the switch off | an empty list, and "not found" by number; "closed", still connected |
| the leader changes map; quits | the listing stays; ends after 60 s |

**PF-03. The window** (M, client-engineer and art-director). Needs PF-02. Accepted when two real clients make a party from different maps and enter, and the original client plays a whole session next to them with nothing new on screen or in its log.

**PF-01 to PF-03 are the smallest useful version:** find people, make the party, go. No drops nor bosses yet, because a dungeon has no monsters before DG-05; and no prizes before DG-07.

**PF-04. One function for the chances** (S, gameplay-engineer). Needs nothing: it can go first. Accepted when the wiki export of the same data is the same byte for byte, and, for each rule and for a player 10 levels below, equal and 10 above the monster, the number is the one the kill draws against.

**PF-05. The drops of a dungeon** (S, gameplay-engineer; the tab by client-engineer). Needs PF-02, PF-04 and DG-05; the rows of the prize need DG-07, the rarity S2-78.

| Test | Expected |
|---|---|
| a file with a spawn, a wave, a threshold and a `noDrops` | the monsters of the first three, each once |
| E2E: two bots of different levels, the same dungeon | each the chance of its level |
| E2E: opened twice; after a new level; a rate of 200 | asked once; asked again; twice the chance and another version |
| 201 rows; 1,601 | two parts; eight, and a warning at the start |
| asked by 50 players of one level | worked out once, no file read |

**PF-06. Attempts** (S, security-engineer with qa-automation). Needs PF-02; before `Enabled` is true. Each packet in each state (dead, trading, in a copy, travelling, character screen), numbers of others, bursts, 50 accounts on one leader, ask and withdraw in a loop. Accepted when no list grows without an end, and 1,000 listings with 200 windows open cost less than 0.05 ms a tick on average.

**PF-07. Other channels** (M, server-core-engineer). Needs C3 and C4 of the channels. E2E: a listing of channel 2 seen on channel 1 within 10 s, asking refused with the channel to go to, and gone 15 s after channel 2 stops.

Not here: a queue that makes parties by itself, marks for good or bad leaders, commands of the chat for the original client.

## 8. Questions for the owner

1. **Does the leader accept each one, or may he leave the door open** (who fits comes in at once)? *Recommended: he accepts, as drawn.* An open door is how a party ends up with who nobody wanted. It can be added later.
2. **Only dungeons, or also parties to hunt on a map?** *Recommended: only dungeons.* A dungeon gives a size, levels and a place to meet; a hunt has none, and the shout serves it.
3. **Is the leader's name in the list, as drawn?** *Recommended: yes.* Names make reputations, and one avoids who left yesterday. The price: a rival guild of his kingdom sees that he is online while he is listed.
