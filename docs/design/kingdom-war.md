# Kingdom war (CG-13, the war)

State: **design only, nothing built.** Off until `Game:KingdomWar:Enabled`. What a public page says is marked with it, what none says is "no public source" and
is a setting, what we chose is "our choice". The quiz has its own page ([quiz-event.md](quiz-event.md)).

Pages: German wiki, [Reichsschlacht](https://de-wiki.metin2.gameforge.com/index.php/Reichsschlacht) as it stood on 13 October 2009, 8 January 2010,
30 May 2010, 19 October 2011 and 18 April 2012 (the same rules), and the German forum's
[event announcement of 29 December 2009](https://board.de.metin2.gameforge.com/index.php?thread%2F53652-event-reichsschlacht%2F=). The pages
[Zugangsmap](https://de-wiki.metin2.gameforge.com/index.php/Reichsschlacht/Zugangsmap) and
[Heiliges Land](https://de-wiki.metin2.gameforge.com/index.php/Reichsschlacht/Heiliges_Land) were written in 2015; they are used only for names and where said.

## 1. The default war

| Step | Rule | Source |
|---|---|---|
| Call | Staff announces it before, then opens it. A notice to everybody | wiki (notice at the start); announcement (dates published) |
| Sign-up | At the Battle Administrator, who sends the character to his kingdom's access ground | wiki |
| Levels | 50 to 99, one war (`MinLevel`, `MaxLevel`) | announcement: 50-70 and 70-99, on some servers one war of 50-99 |
| Access ground | The kingdom fights its way through monsters to a boss, which gives a key | wiki (the Evil Yellow Tiger Spirit) |
| Fall there | To the village; he may sign up again while his kingdom's gate is shut | wiki |
| Gate | The key is dragged onto the seal. After 10 s everybody of that kingdom on the access ground is moved to the Holy Land, and the Administrator admits no more of it | wiki (key, gate, move, no more entry); seal and drag: pages of 2014 and later; 10 s: no public source (`GateSeconds`) |
| Round one | The kingdoms fight each other. When one reaches 250 points, the one with the fewest goes out and is moved away | wiki (a set number, fewest goes out); 250: no public source (`RoundPoints`) |
| Round two | The two that stay fight on and monsters appear. The first to 250 points from monsters and players wins; the other is moved away | wiki; 250: no public source |
| Fall on the Holy Land | The first and second time he stands up at his kingdom's start there; the third time he goes to the village, out | wiki (three deaths); where and how he stands up: no public source |
| Boss | The winning kingdom has 10 minutes to kill the Elite Nine-Tails | wiki |
| Bonus | If the boss falls, the winning kingdom has a bonus for a time | wiki (drop and experience rate as examples); amounts and time below |

**Points** (no public source, `Game:KingdomWar:Points`): a victim of level 30 to 39 counts 1, 40 to 49 counts 2, 50 or more counts 3. The killer's blow counts.
In round two **a monster counts 1** (our choice, `MonsterPoints`). Each round starts from 0 (our choice; the pages of today say so too).

**The bonus** (our choice): +50 % experience and +20 % drop for 12 hours, for every character of the kingdom. 50 % for 12 hours is what the wiki of 2014 gives
the first place of its later form; no page of 2009 to 2012 gives a number.

**Falls and returns** (no public source, each a setting): he stands up with full HP and SP and 5 s in which neither player nor monster can hurt him; his own blow
or skill ends it. A fall on the war grounds costs no experience and no item. Scrolls of return and town do not work there, nor does any other travel. Who logs
out stays signed up with the falls he has left, and logs in on the ground his kingdom is on if the war is on and his kingdom still in it; else where he came from.

**On the war grounds** only players of different kingdoms can hit each other; duels, guild wars, private shops and trade are refused (our choice).

**The key** is a cell of the bag in memory, never a row ([dungeon-pieces.md](dungeon-pieces.md), P2). It goes to the bag of who kills the boss; if he leaves the
ground or falls, it lies on the ground for his kingdom. The boss comes back after `BossBackSeconds` while the gate is shut (our choice).

## 2. Rules always on (our choice)

- Level is asked at each sign-up, at each login into the war and at the gate.
- A victim counts at least 1 in a war that is open to his level, whatever the table says.
- The same killer and victim count again only after `SameVictimSeconds` (300); before that the kill counts 0.
- One character of each account in a war.
- Every round has a time limit, so every war ends: access 15 min, round one 20 min, round two 20 min (no public source), boss 10 min (wiki).
  At the end of the access time a kingdom whose gate is shut is out. At the end of round one the kingdom with the fewest points goes out; of round two the one
  with the most wins. Between equal scores, the one that reached it first is ahead; a round two with 0 to 0 has no winner.
- Points count, and players of the Holy Land can hit each other, only once every gate has opened or the access time is over.

## 3. Few, uneven, many

- **A kingdom with nobody** signed up is left out. With two kingdoms there is no round one. With one the war is called off: no bonus.
- **A kingdom that empties** during a round (all fallen three times or gone) is out at once; the round, or the war, goes on with what is left.
- **Uneven kingdoms** are not evened: no page does it. Each kingdom has the same limit, `Places`, 100 (our choice).
- **A server that stops:** the war is lost, nobody gets a bonus, everybody logs in where he came from (the saved position is the way out, as in a dungeon).
  A bonus already won stays.
- **The load.** The quiz measurement ([quiz-event.md](quiz-event.md)) is the only start: 200 players all in view, walking, about 5 MB/s in all and 25 KB/s each;
  what is sent grows about with the square of those in view, so 300 on one spot would be near 11 MB/s by walking alone. A war adds blows, skills, damage
  numbers, monsters and falls, none measured. Every mass move (the gate, the removals, the end) is 20 players a tick, as the quiz does.
  **To measure before `Places` goes up:** 300 players in one view fighting with skills, the tick (median and longest) and the bytes; 100 moved through a gate
  with their reconnections; round two's monsters appearing with both kingdoms there.

## 4. Later forms, off and not designed

- Several level bands, one war each; points for places over a season, with prizes.
- No fixed bonus (operator's choice of reward); an automatic war by the calendar.

## 5. What the server has and the war uses

| From | What |
|---|---|
| Quiz | one event object run by the tick on the monotonic clock, its staff command, one character an account, refusals while inside, 20 moved a tick |
| Dungeon copies | one copy of each access ground and of the Holy Land, with a place that saves the way out and takes him back at a login (`Place`) |
| Copy rules (`ICopyRules`) | the fall of a player and of a monster, with who killed; no death loss; monsters spawned from the file, since a copy has none of its own |
| Dungeon keys and seals | the key and the seal |
| Restart rules (`RestartRule`) | standing up at a given point with full HP, after a wait |
| Guild wars | score lines to those who fight; travel refused near an enemy is already there |
| Arenas | everybody checked (alive, no window, no duel) in one step of the tick before being moved |
| Server flags | the bonus and its end time, one flag a kingdom, kept over a restart |

**New:** the war's states and score; who may hit whom on its grounds; protection against players; the kingdom bonus in the experience and drop rates (added on
top of `Game:Rates`, outside `TimedExpBonusCap`, our choice).

## 6. The client

It needs nothing new and there is **no new packet**. It already lets a player hit another kingdom. It is shown:

| Shown | By |
|---|---|
| Call, rounds, score, who went out, winner, time left | notices (chat, 0x04); the score on each change at most once every 5 s |
| Sign-up and its refusals | the quest window (0x2D, answer 0x1D) |
| Moves to and between grounds | warp (0x41) |
| The key and its use | the item packets (0x15) and give item (0x53) |
| Falls, standing up | death (0x0E), removal (0x02) and show again; the protection as the faded look of the restart |

The client has no score window for this war and shows no rate bonus: a line at login says the bonus and how long it lasts. To be confirmed with the real
client: two kingdoms hitting each other on these maps, and dragging the key onto the seal.

## 7. Staff

`/kingdomwar announce <minutes>`, `open`, `status`, `close` (no more sign-ups), `stop` (ends by force, everybody home, no bonus). Nothing else is needed to
run one: the rounds advance by themselves. Staff may walk the grounds and are never counted.

## 8. The operator's data

No map, monster table or item ships. The operator gives, in `kingdom-war.json` in the data folder and checked at the start:

- the Administrator's number;
- for each kingdom, its access ground: map, entry, the monsters and where, the boss, the seal; three maps or three corners of one;
- the Holy Land: map (the wiki names three lands, ice, fire and desert: the operator picks one per file), each kingdom's start, round two's monsters, places
  and time to come back (the Ice Land page of 2022 gives 90 s), the last boss;
- the key's item number, which no drop, shop or quest may give.

The maps are listed in `Game:Maps:Closed`, so nobody walks or warps into them.

## 9. Pieces, each able to go in alone

| # | Piece | E2E |
|---|---|---|
| KW-1 | The file, its checks and the settings, off | unit tests: a wrong file stops the start |
| KW-2 | Call, sign-up, access copies, levels and accounts, stop; refusals on the grounds | two kingdoms sign up and are sent home by `stop` |
| KW-3 | Access ground: monsters, boss, key, seal, the gate and the move | a key opens the gate and only that kingdom moves |
| KW-4 | Holy Land: who may hit whom, falls and standing up, protection, three falls | falls counted; a relogin keeps them |
| KW-5 | Points and round one, with its time limit and the few-kingdom cases | the weakest goes out at the target and at the time |
| KW-6 | Round two, last boss, end | a winner kills the boss; a boss left alive gives nothing |
| KW-7 | The kingdom bonus, kept over a restart | experience and drop with and without it |
| KW-8 | Load: the measurements of section 3 | probe, not an E2E |
