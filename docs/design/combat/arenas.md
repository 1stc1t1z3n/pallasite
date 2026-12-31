# Arenas: one against one and two against two (AR-01 to AR-08)

Author: `tech-lead`, 22 Dec 2026. State: **approved** (22 Dec 2026). It stands on the copies of maps of [instances.md](../dungeons/instances.md) and on the split of
the study `docs/project/features-study.md`: the fight is in the core, the queue and the rankings are a feature ([ADR-008](../../decisions/ADR-008-features-as-modules.md)).

**Decided by the owner:** one against one and two against two; one queue, from level 50; two rankings, 50 to 74 and 75 to 99; each with
their own equipment, with nothing evened out; after the guild wars, which are done. The rest is of the tech-lead. The four choices of section 8 are defaults
until the owner says otherwise.

**In short**
- A match is **a copy of a map without monsters**, with two teams, and each player has a **place** in it, the same as in a dungeon.
- The core knows who may hit whom, the rounds and who won. It does not know about queues, levels or points.
- **Nothing of a match is saved.** The database always has the player where he was called from. After a crash there is nothing to repair.
- Nothing is charged and nothing is given: no yang, no items, no experience. Only points.

## 1. What a match is

| Piece | What it holds | Where it lives |
|---|---|---|
| **Match** | number, copy of the map, two teams, state, round, clock | `MatchManager` (core) |
| **Place** | character id, the copy, the entry, the exit, absent since when | the places of DG-03, by character id |
| **Queue, calls** | who waits, since when, for what size; who was called and has not answered | the feature |
| **Points** | one number for each ranking | table `PlayerScores` (core), section 5 |

All but the points is in memory and belongs to the tick (ADR-001): no lock and no `await`.

```
created ──> waiting (60 s at most) ──> countdown (10 s) ──> round (1:30 or 2:30) ──> ended (15 s) ──> closing ──> gone
                 └── a team is missing ──> ended     ^________________________│  one team has not won 2 yet
```

**What this asks of DG-03, which is not built yet:** the place must not know about dungeons. It is *character, copy, entry, exit*, and the
dungeon and the match each keep their own things (deaths and prize there; team here). The line in `SyncPosition`, the choice of the character and
the look once a second are then written once.

**The limit of copies is shared.** `Game:Dungeons:MaxCopies` (30) counts all of them, so 30 duels would shut the dungeons. The feature has its own
limit below it: `MaxMatches` 10.

## 2. The life of a match

### Called (feature)
1. A player enters the queue with `/arena 1` or `/arena 2`, from any map of the process. For two against two **a party of exactly two** enters
   together, by the leader. `/arena leave` takes them out.
2. Once a second the queue looks for a match (section 4). Those chosen read who they fight and have **20 seconds** for `/arena yes`. Here each
   one confirms, unlike in the dungeon: they are not standing at a door, they may be far away or in the middle of something.
3. Who does not answer, or says `/arena no`, leaves the queue and waits 2 minutes to enter again. The others go back to the place they had.

### Made (core)
With the last yes, `IMatches.TryStart(teams, rules)`, in **one step of the tick**, with no `await`:

1. **Check everybody**: online, alive, with no place in another copy, not leaving, no trade, shop, storage or dialog open, no duel, no hit given or taken in
   the last 10 seconds.
2. If anything fails, nothing happens. The answer says who and why; the feature takes that one out and puts the others back.
3. Make the copy and the places, and warp each one. The **exit is where the player stands**. He comes back to the same point, so the arena takes nobody anywhere.

### Waiting
The road is the one of every warp: the client connects again. Until all are inside, or 60 seconds have passed, nobody can hit. If a whole team is
missing the match ends there: the team that came wins, and the other loses points as in any defeat.

### Rounds
**The first team with two rounds won wins. Three rounds at most.**

| When | What the core does |
|---|---|
| Before each round | everybody stands up, is put at the start point of his team (as when changing floor in a dungeon), full life and SP, and what the opponents put on him goes (poison, slow, fire). **Waits of skills go on**, so nobody saves everything for one round. 10 seconds, counted in the chat; hits do not count |
| A player dies | he lies there until the round ends. Both restarts are refused with a text |
| A whole team is dead | the other wins the round. Both in the same tick: nobody does |
| The time of the round is over: **1:30** in one against one, **2:30** in two against two | the team with more life wins, in percent of its maximum, both players added. The maximum is each one's at the start of the round and it stays in the sum if he leaves (who left has no life): leaving does not raise the percent of the team. Equal: nobody |
| Three rounds and nobody has two | who has more wins; with the same, a draw |

### Left

| How | What happens |
|---|---|
| Lost connection, quit, character select, `/arena leave`, a warp by a GM | **out of the match for good**, and **it counts as a loss for the scores** (the one who leaves loses, however the match ended); his place goes. In two against two his partner goes on alone. With nobody left the team has lost |
| The party ends, or changes | nothing: the teams are by character |
| The match ends | 15 seconds to read the result, then all are warped to the exit, standing up |

*Why there is no coming back.* A character that enters the game has full life (`PlayerEntity.LoadAsync`): the 3 minutes of the dungeon would be a free
heal in the middle of a fight, and would let a loser stop the clock.

### Longest life and the one end
A match has a **longest life** (waiting, three rounds with their countdowns, the result and 30 seconds more): then it is closed, whatever the state. There is **one end** (`MatchManager.Close`) and every way out ends in it: the result goes out if it did not, everybody is freed and the match leaves the registry, even if a call of the host fails. The server stopping closes all of them, with no winner.

### Ended
The result goes out **once**, on the tick where it is known, as the event `MatchEnded` (number, teams, winner or none, rounds, who left). It does not
wait for the copy to close. The core closes the copy as any other.

If the feature is gone or fails, the match runs to its end and everybody goes home: only the points are missing.

## 3. The fight

`PvpManager.CanAttack` is asked by every hit, melee, ranged, skill and push. A match is **the first thing it looks at**, and its answer is final:

| The two players | May hit |
|---|---|
| in the same match, in opposite teams, both standing, in a round | yes, whatever the kingdom, party or guild |
| in the same match, in any other case | no |
| one in a match and the other not | no. It cannot happen: they are on different maps |
| neither in a match | as today: guild war, kingdom, duel |

| Today | Change |
|---|---|
| `PlayerEntity.Damage` asks the duel and then the guild war what a death was | asks the match first: no murder, no war point, no alignment |
| Healing and buffs go to anybody of the same kingdom near (`PlayerEntity.Skills`) | in a match, to the own team only. Without this one heals the opponent by mistake |
| The two restarts (`RestartHereCommand`, `RestartTownCommand`) | refused in a match |
| `ItemUseHandler` | in the countdown and the round, **nothing is used**: potions, effect items, speed potions, books, boxes are refused with a text. The fighters bring their equipment; wearing and taking off is as today |
| `/pvp`, trade, shop, storage, market, mount, dropping an item or yang | refused in a match. **Dropping matters:** what is on the ground of a copy goes when it closes |
| The client only lets one hit a player of his kingdom in a duel | each opponent is announced with the packet of the duel (`Pvp`, mode of the fight) when a round begins, and taken back at the end. Only to those inside |

**"May this player do this now, and if not, why?"** is written once and asked by all: the market has it already in its branch (`MarketService.WhyNot`), and the
dungeon and the match have the same list. It becomes one question of the core (AR-01).

**The map.** A setting of the feature: a name and two points for each team. It has to be a map that the client has. The start checks that the points are inside, on
free ground and **out of a safe zone**: there nobody can hit, and the zone is asked before anything else. An error stops the start.

**Own equipment:** no bonus is changed, limited or evened out. The one with better equipment has the advantage, as outside.

**Stuns, in a match only.** The first stun on a player is whole and opens a window of 10 seconds, counted from its start. A second stun inside the window lasts half as long and a
third does nothing. A stun that does nothing is not counted and does not move the window. Once the 10 seconds have passed the next stun is a first one again. The count starts
anew at the start of each round, and a new match starts with none. Every source follows it (skills and the stun of items), because it is in `Entity.StartStun`. Outside a match
nothing changes. Slow and the other controls are not in this rule.

### Slow in a match (S2-110, choice 2 is built)

The owner took choice 2 on 26 Dec 2026: in a match the first slow on a player lasts 4 seconds at most, the second half of that and the third nothing, inside 10 seconds from the first one that counted (`PlayerEntity.SlowAllowed`). Outside a match nothing changes. What follows is the reasoning, written before it was built.

**Today.** A slow takes 30 points of movement speed (`SlowPoints`; a player starts from 100). It does not stop anybody: the player still walks, hits and uses skills. A slow already on
is not started again, but a new one may begin as soon as it ends. The slow of items lasted 4 seconds then and lasts 20 now (`BonusSlowSeconds`, the classic's number). There is also a skill whose slow lasts more than 10 seconds and
that may be used again before it ends. So the rule of the stun, copied as it is, would do nothing against it: its window of 10 seconds is over before a second slow can begin.

**The choices**, with the seconds slowed in a round of 90 seconds. They are the most possible: every slow lands, and as soon as it may. In a fight there are fewer (the chance, the
immunity, the distance). The long slow is taken as 20 seconds.

| Choice | Long slow | Slow of items | Longest time slowed without a break | What the player feels |
|---|---|---|---|---|
| Today, no rule | 90 | 90 | the whole round | one slow may follow another until the round ends |
| The rule of the stun as it is (10 seconds from the start of the first) | 90 | 54 | the whole round | it helps against items and not against the skill |
| **1.** The window counts from the **end** of each slow: whole, half, nothing until 10 seconds without one | 70 | 36 | 30 | the skill keeps its length: one that lands takes a third of the round. Items lose the most |
| **2. (recommended)** The rule of the stun, and **no slow lasts more than 4 seconds**: 4, then 2, then nothing, in 10 seconds from the start of the first | 54 | 54 | 6 | he is caught, and every 10 seconds he has at least 4 at his own speed to come near or get away |

**Recommendation: 2.** It holds for a slow of any length, because the first and the second always fit in the window. It is easy to say: "in the arena a slow lasts 4 seconds, the
second in a row half, the third nothing". And it is the window that the stun already has.

What it costs: the first slow of items stays whole, but the long skill loses most of its slow in a match. It keeps its damage, its area and its chance to slow, and outside a match nothing
changes. If 4 seconds is too short for it, the longest time may go up to 6 (6 and 3 still fit in 10); with 5 the most in a round is 67.5 seconds. No bonus of the equipment is changed or limited.

The details of choice 2:

- The length is cut to 4 seconds first, and halved after if it is the second: a long slow gives 4 and 2.
- **Slow and stun are counted apart:** a stun does not shorten a slow, nor the other way round.
- The rest is as for the stun: a slow that does nothing is not counted and does not move the window, the count starts anew at each round, skills and items both follow it,
  and it is for players in a match only.
- The strength stays at 30 points; only the time changes.

The cases a test must cover, for choice 2: a slow of 20 seconds lasts 4, the second 2, the third nothing; a slow of 3 seconds lasts 3, then 1.5; 10 seconds after the start of the first, 4
again; a refused one does not move the window; a new round starts anew; a stun and a slow do not count for each other; outside a match a slow of 20 seconds lasts 20.

If the owner wants no rule, this part becomes one line: slow has no rule in a match, by decision.

## 4. Who fights whom

One queue. The size (one or two) is what the player asked for; the two sizes never mix.

1. The one who waits longest is looked at first. For him, the one with **the closest points of the same ranking**: 50 to 74, or 75 to 99. A pair counts by its highest
   level and by the average of its points.
2. The distance accepted starts at 100 points and grows 50 every 10 seconds, with no limit. With few players everybody finds somebody.
3. After 90 seconds without an opponent of his ranking, one of the other is accepted. **That match moves no points**, and the call says so: the points of
   two rankings cannot be compared, and a level 50 should not lose any against a 99.
4. The same two do not meet again within 10 minutes if there is anybody else.

### Hours, busy players and the limit (decided with the queue)
- **Hours** (the owner's): the arena is open **21:00 to 23:30 every day, and Saturday and Sunday 14:00 to 19:00** (`Features:arena:Windows`, in the zone of the players). Outside them, entering is refused with the next opening. When a window closes, those waiting leave the queue with a text; calls and matches already running finish.
- **One who is in the queue and walks into a dungeon, a war, a trade or a shop** is *skipped* while the core's check (`IArenaMatches.WhyNot`: dead, in a match, a trade, shop or dialog open, in a duel, a hit in the last 10 seconds, in a place in another copy, in a running guild war) refuses him, and **leaves the queue after 30 seconds** of it, told why (`BusySeconds`). One who goes offline leaves at once, with no wait. A call is checked again by the core when the match starts, in one step.
- **Lengths of time use the monotonic clock**; the wall clock is read only for the hour of the day, so a clock that jumps changes no wait and no call.
- **Who meets whom:** two characters of one account, or of one party who queue alone, are never opponents. The queue holds at most 200 players. An opponent is shown only as class and level; the name appears when the match begins.
- **A "no", `/arena leave`, a logout or the character screen while a call is open** are all a refusal: the call goes with the entry, and the wait of `RefuseMinutes` is the account's, not the character's.
- **A start that cannot happen now** (no free copy, or the core's answer is "not available") keeps everybody in the queue and tries again 10 seconds later.

## 5. Points and rankings

**Four lists:** two ranges of level, each with one against one and two against two. Everybody starts at 1000 in each. Who goes from 74 to 75 starts the other list at
1000 and is no longer shown in the first.

- **How much:** the usual formula of chess (Elo), with 32 as the most a match can move. Between equals, 16. Winning against somebody much better gives more. What one side wins
  the other loses. In a pair both move the same, by the average of the two. Never below 0 (there the loser loses less than the winner gains).
- **Draw:** by the same formula, with half a win.
- **Arranged matches:** nobody chooses the opponent, which is most of the protection. The third match in a day between the same two, and the ones after it, moves no points.
- **To be listed:** 10 matches in that list. The list has 100 names, is read at most every 30 seconds for everybody, and leaves out the banned and the staff, as `GET /rankings/level` does: `TopAsync` does it in the core, because a feature does not know who is banned.
- `/arena top` shows the first ten, `/arena me` one's own points.

### The numbers of the first season (a season may change them)

The points, rankings and waits of this table are off until `Features:arena:Season:Open` is true: the matches run and their record (matches, wins, losses, streak, best, last matches) is counted, and `/arena top` and `/arena me` say that the season is closed.

| What | Value |
|---|---|
| Start, K | 1000 in each list; K 32 (16 between equals), the formula of chess, rounded to the nearest |
| Draw, forfeit | a draw is half a win; a forfeit (give-up, logout, the time runs out) is a defeat at the normal formula and a win for the other |
| Left before the first round (or never came) | nothing moves and nothing counts; who left cannot queue for 5 minutes (`LeaveWaitMinutes`), 10 the second time on the same evening, and so on up to an hour; the others go back to the **head** of the queue |
| The same opponents, per day | 1st match 100 %, 2nd 50 %, 3rd and after 0 (and they do not count towards the ten). Per pair of **accounts** across the teams, also in two against two, so changing the partner does not help. The day changes at 06:00 (arena time zone), as for the dungeons. Kept in memory: a restart forgets the day's counts |
| A match that counts half | the **points** go by half, the win does not: it is a whole win (and a whole defeat, and a whole match for the ten) |
| The points are written | in one write for the match, which a stopping server waits for (up to 15 s); a match that ends as the server stops is aborted and counts for nothing |
| Stalling | a round that runs out of time goes to the team with more life, and to nobody if it is equal; one player cannot turn a lost series into a draw by waiting: a draw needs a round to each and then both to stand still in the third |
| Counted once | by the number of the match; a match that was aborted (server stopping, a failure) counts for nothing; a match of the other ranking moves no points |
| Listed | from 10 matches in that list (`MatchesToBeListed`); the list is read at most every 30 s |
| Lists | `points`, `wins`, `losses` and `matches` (draws count as matches, so a fourth list), each `-50-1`, `-50-2`, `-75-1`, `-75-2` |

**Ranks** (the number goes to the client, which has the emblems; configurable: `Features:arena:Season:Ranks`, a list of `From`, `Pt`, `En`):

| Number | Pt | En | From |
|---|---|---|---|
| 0 | Por provar | Unproven | fewer than 10 matches in that list |
| 1 | Recruta | Recruit | below 1000 |
| 2 | Soldado | Soldier | 1000 |
| 3 | Veterano | Veteran | 1150 |
| 4 | Capitão | Captain | 1300 |
| 5 | Campeão | Champion | 1450 |
| 6 | Lenda | Legend | 1600 |

The arena information (notice kind 6) carries the rank, the points and the points to the next rank to a client that asked for notices; others read them with `/arena me`. With the season closed the rank is 0.

### Where the points live
The study proposed to keep them with the player, as the flags of a quest. **That does not work here:** who leaves in the middle has to lose, and by then he is not in
the game, or is in another process. So they are **never kept in memory**. One table of the core, for any feature:

`PlayerScores`: feature, list, character, value. The key is the first three; an index on feature, list and value (highest first). A real foreign key to the
character, with cascade, so that deleting a character or an account takes them.

The record of a player lives in the same table, in lists named by kind, range and size (`points-50-1`, `matches`, `wins`, `losses`, `streak`, `best`): a win adds 1 to
`streak`, a loss or a draw sets it to 0, and `best` is raised to `streak` in the same transaction. The last matches are the table `PlayerScoreEntries` (feature, list
`last-...`, character, id, the other character, time, points change, result), the newest 10 of each character; the write that adds one deletes the older ones by the
index (feature, list, character, id). A match's points, record, streak and entry are one write. Each side writes to its own ranking's lists. A match between two rankings moves no points and
counts for no matches, wins, losses, streak or best (a high player would get free wins from a low second character, and a new one would reach the listing without
risk): it is only in the last matches of both, with 0 points. The streak grows only at the first meeting of the same opponents in a day (the second still gives half
the points and is in the last matches); a loss or a draw ends it at any meeting. While the season is closed (a beta) the points are off, and the matches count for matches,
wins, losses, streak, best and last matches with 0 points; the waits for leaving are not counted. The ranking row's class and guild name are read from the character and guild tables in the same query as the list.

- Read outside the tick, when entering the queue and for the list. The formula uses the points read when entering.
- Changed only by adding (`Value + x`, not below 0), all the players of a match in **one transaction**, outside the tick. A crash before it: that match gave nothing to anybody.
- The first change of a character makes his row, from the start value that the change carries (1000 for points, 0 for wins).
- **A character deleted in the meantime is left out, and the others get theirs.** If not, who leaves a match of two against two and deletes the character would take the points from the winners.
- They are not worth yang or items, so they need no write unit of the player (ADR-003). A write that fails is tried three times and then goes to the log with the match.
- This is steps 5 and 6 of the study in one, and smaller than the two.

For each list the feature keeps three: points, wins and defeats. That is all it saves.

## 6. What the contract gets

| In `Pallasite.API.Features` | What it is |
|---|---|
| `IMatches.TryStart(teams, rules)` | makes the match, or says who cannot and why |
| `IMatches.Leave(player)` | for `/arena leave` |
| `MatchEnded` (`IOn<T>`) | the result, once |
| `IPlayerCheck.WhyNot(player)` | the question of section 3 |
| `IScores.AddAsync`, `GetAsync`, `TopAsync` | the table of section 5, only the feature's own rows: the core puts the name, and no call takes one |

A listener that fails is left out of its event until the restart (ADR-008, point 4). If that happens to `MatchEnded`, the queue **closes** instead of making matches that give
nothing: the feature notes each match it starts, and with three that never ended it stops and says so.

Settings (`Features:arena`): `Map`, `Points` (two for each team), `MinLevel` 50, `UpperFrom` 75, `MaxMatches` 10, `RoundSeconds` 90 for one against one and 150 for two against two, `AnswerSeconds` 20, `RefuseMinutes` 2,
`OtherRankingAfterSeconds` 90, `MatchesToBeListed` 10.

**One process**, as the dungeons: the queue, the map and the players who enter have to be in the same one. The rankings are of all. The way to more is DG-13.

**Cost.** A copy without monsters is about 85 KB and 0.04 to 0.09 ms to make (measured for the dungeons). Ten matches are 40 players who would fight outside too. The queue is
looked at once a second.

## 7. The steps

Each is one PR and changes nothing for a player while the feature is off. Numbers for the `producer` to confirm.

| Step | Size, owner | Waits for |
|---|---|---|
| AR-01 The question "why not now" | S, gameplay-engineer | the market's branch with it (ME4) in `main` |
| AR-02 The match: teams, places, who hits whom | M, gameplay-engineer | DG-02 (b), DG-03, AR-01, and the test with the real client below |
| AR-03 Rounds, deaths, leaving | M, gameplay-engineer | AR-02 |
| AR-04 `PlayerScores` | M, persistence-engineer | nothing; its migration goes after the ones of the market and of the pending names |
| AR-05 The contract | S, server-core-engineer | AR-03, AR-04 |
| AR-06 The queue | M, gameplay-engineer | AR-05, S1-142 (a bot that warps) |
| AR-07 Points and rankings | S, gameplay-engineer | AR-06 |
| AR-08 Security review and load | S, security-engineer and qa-performance | AR-07 |

```
ME4 ──> AR-01 ──┐
DG-02b -> DG-03 ┴─> AR-02 -> AR-03 ─┬─> AR-05 -> AR-06 -> AR-07 -> AR-08
                          AR-04 ────┘   S1-142 ──^
```
AR-04 can start today. With AR-06 there is something to play, without points.

**First, with the real client** (together with the tests of DG-03): two characters of the same kingdom that get the duel packet from the server, without `/pvp`, can hit each other; and two pairs, the right ones.

### AR-01. The question
| Test | Expected |
|---|---|
| each reason alone: dead, leaving, duel, trade, shop, someone's shop, storage, dialog, a hit 9 seconds ago | that reason |
| a hit 10 seconds ago | none |
| the tests of the market | green without changes |

### AR-02. The match
| Test (E2E, except where said) | Expected |
|---|---|
| two bots are put in a match | the same copy; the database has where each one stood |
| two matches at the same time | no packet of one reaches the other |
| unit, table: same kingdom, same party, same guild, guilds at war, before the round, after it, one dead | who hits whom as in section 3 |
| a kill between players of one kingdom | no alignment lost, no war point, no duel |
| a heal of an area with a partner and an opponent of the same kingdom near | only the partner |
| each thing refused in section 3 | refused with its text, nothing moved |
| one of four cannot (each reason) | nobody moves, no copy, the answer has who and why |
| the server stopped and started in the middle | everybody where he was called from |
| unit: a point outside, blocked or in a safe zone | the start stops, with which one |

### AR-03. Rounds
| Test, with a false clock | Expected |
|---|---|
| 2 to 0; 2 to 1; 1 to 1 and a draw; three draws | the winner, or none |
| both die in the same tick | nobody wins the round |
| the time ends at 40 % against 41 % | the second |
| a poisoned player when the round ends | clean and full in the next; the wait of a skill goes on |
| the last one alive dies of poison one tick after the opponent died | the round was already his |
| leaving before the first round, in the middle, in the 10 seconds, after the result | lost, lost, lost, does not count |
| a pair loses one; then the other wins the round | the pair can still win |
| a team never arrives; nobody arrives | the other wins; ended with no winner |
| the copy closes | zero entities, zero places, everybody at the exit and alive |
| **property**, 1,000 matches with random deaths, exits and clocks | one result each, no place left |

### AR-04. Scores
| Test (the three databases) | Expected |
|---|---|
| four rows in one call, the database refuses the third | none changed |
| four players, one of them deleted | the other three get theirs |
| taking 30 from 20 | 0 |
| 200 adds at the same moment on two processes | the sum is right |
| a character deleted; an account erased | no row left |
| the best 100 of 50,000 | by the index, no scan |
| a feature asks for another's list | not possible: the name is put by the core |

### AR-05. Contract
A feature of the tests, outside the assemblies of the server, starts a match and hears the end once. With it throwing on `MatchEnded`: the players go home.

### AR-06. The queue
| Test (E2E with bots; rules as unit tests with a false clock) | Expected |
|---|---|
| two bots enter, are called, say yes, one wins | the match; each one back where he was |
| one does not answer | out, and 2 minutes to wait; the other is still first |
| entering twice, with two sizes, below level 50, a party of three, a member who is not the leader | refused with a text |
| leaving the game while waiting, called, or after saying yes | out of the queue, and the other goes back to it |
| points 1000, 1040 and 1500 waiting | the first two, at once |
| 60 and 80 alone in the queue | after 90 seconds, told that it moves no points |
| the eleventh match | waits, and those in the queue read it |
| `MatchEnded` left out | after three matches the queue closes |

### AR-07. Points
| Test | Expected |
|---|---|
| table of the formula: equals, 400 apart both ways, draw, a pair | what one side wins, the other loses |
| who leaves in the middle and enters again before the end | his defeat is in the list |
| the third match of the day between the same two | no points |
| from 74 to 75 | in the second list from 1000; not in the first |
| 9 matches; 10 | not listed; listed. A banned one never |
| the database refuses | the match ends as usual; the log has it |

### AR-08. Review and load
Attempts: a packet of each kind from inside a match, commands in bursts, warping in each state, logging in twice, two accounts that try to meet, throwing on purpose from a listener. Load: 10 matches with 40 bots and 200
more outside, within the targets of the tick; 500 matches opened and closed, with the memory as before.

**Later, only if asked:** a partner found by the queue for who comes alone (healing and buffs only work inside a kingdom, so the pair would have to be of one), watching a match,
seasons, prizes (they need the operation "spend and give" of the study), several processes, five against five.

## 8. Defaults, and what is left to see

**Defaults, until the owner says otherwise**

| | Default | Why |
|---|---|---|
| Items used | none in a countdown or a round (owner's rule: own equipment, nothing drunk or used). Effects already on when entering stay | with them, a fight between equals is of who has more potions |
| Rounds | the best of three; 1:30 each for one against one, 2:30 for two against two | the window the owner has seen and liked |
| The other range of level | accepted after 90 seconds, and that match moves no points | with few players nobody waits for ever |
| To win | the place in the ranking, nothing else | a prize can come later |

**With the real client:** the duel packet between players of one kingdom without `/pvp`; that the names of the opponents show as enemies; that `CloseRestartWindow` closes the window of the dead between rounds.

Seen with a real client on 31 December 2026: a match one against one and one two against two, each to its end; the ranking in both sizes; a
player who disconnects inside a two against two; a call that nobody answers. Not tried yet: a disconnect in one against one, the ranking from
level 75. The points above stay open until each is noted as seen.

**By the `art-director`:** which map of the client serves: small, flat, outside a safe zone, with two sides.
