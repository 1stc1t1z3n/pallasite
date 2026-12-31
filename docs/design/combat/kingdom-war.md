# Kingdom war (CG-13, the war)

State: **built: the operator's file, its checks and the settings (KW-1); the call, the sign-up, the access grounds and the stop (KW-2); the monsters, the key, the gates and the access time (KW-3); hitting, falls and logout on the Holy Land (KW-4); points and round one (KW-5); round two, the last boss, the end and the bonus (KW-6); the load measurement is written (KW-8) and not yet run at full size.** Off by default (`Game:KingdomWar:Enabled`), and to stay off until the measurements of section 3 are in. What a public page says is marked with it, what none says is "no public source" and
is a setting, what we chose is "our choice". The quiz has its own page ([quiz-event.md](../events/quiz-event.md)).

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
| Gate | The key is dragged onto the seal. After 10 s everybody of that kingdom on the access ground is moved to the Holy Land, and the Administrator admits no more of it. The notice to everybody says which kingdoms' gates are still shut | wiki (key, gate, move, no more entry); seal and drag: pages of 2014 and later; 10 s: no public source (`GateSeconds`) |
| Round one | The kingdoms fight each other. When one reaches 250 points, the one with the fewest goes out and is moved away | wiki (a set number, fewest goes out); 250: no public source (`RoundPoints`) |
| Round two | The two that stay fight on and monsters appear. The first to 250 points from monsters and players wins; the other is moved away | wiki; 250: no public source |
| Fall on the Holy Land | The first and second time he stands up at his kingdom's start there; the third time he goes to the village, out | wiki (three deaths); where and how he stands up: no public source |
| Boss | The winning kingdom has 10 minutes to kill the Elite Nine-Tails | wiki |
| Bonus | If the boss falls, the winning kingdom has a bonus for a time | wiki (drop and experience rate as examples); amounts and time below |

**Points** (no public source, `Game:KingdomWar:Points`): a victim of level 30 to 39 counts 1, 40 to 49 counts 2, 50 or more counts 3. The killer's blow counts.
In round two **a monster counts 1** (our choice, `MonsterPoints`). Each round starts from 0: the
[wiki page as revised in January 2023](https://de-wiki.metin2.gameforge.com/index.php?title=Reichsschlacht&oldid=266543) says so; those of 2009 to 2012 do not say.

**The bonus**: +50 % experience for 12 hours (wiki of 2014) and +20 % drop (our choice). It is the whole kingdom's: every character of it has it, whether he fought or not, also one that logs in later or is made later. It ends at
a fixed hour of the clock, `BonusHours` after the boss falls: the time runs while a player is away and while the server is stopped, and a change of the
server's clock moves what is left by as much.
50 % for 12 hours is what the wiki of 2014 gives the first place of its later form; no page of 2009 to 2012 gives a number. It is written once, when the last
boss falls by the winner's blow, as a flag of the server with the time it ends, so a restart of the server changes nothing. A second win while it runs renews the time and
never adds to the amount.

It stands **beside the timed experience bonuses, outside their limit** (`Game:Rates:TimedExpBonusCap`): with the defaults, up to +100 % from those and +50 %
from the war make **+150 %**, before what worn items give and the server's rate. The most one kill gives stays as it is ([exp-rules.md](../characters/exp-rules.md)).

**After the boss** the war ends and everybody goes home 60 s later (our choice, `AfterBossSeconds`: time to pick up what it left). A war that staff stop or that
a server's stop ends gives nobody a bonus. A kingdom that is out, and everybody of a war that is over, hits nobody and nothing on the war maps while he
waits to be moved; no player hits him either, and his fall counts no points. A last boss that falls without a blow of the winner ends the war at once, with a line that says so and no bonus. Round two's monsters are those of the file's Holy Land, each back `respawnSeconds` after it dies.

**Falls** (no public source; the seconds, the full life and the number of falls are settings): he stands up with full HP and SP, with the protection of the restart for 5 s, in which neither player nor
monster can hurt him; his own blow or skill ends it. A fall on the war grounds costs no experience and no item. Scrolls of return and town do not work there,
nor does any other travel.

**Logout and login.** A fall is counted in the step of the blow that kills and written in the same unit as the death, so a logout or a restart of the character
gives none back and cannot come before it. Who logs out stays signed up with the falls he has left. If the war is on and his kingdom still in it, he logs in at
his kingdom's start on the ground it is on, with the HP and SP he left with and no protection (one who had fallen stands up as after a fall); else where he came
from. So a logout in a fight heals nothing.

**On the war grounds** only players of different kingdoms can hit each other. Duels, guild wars, private shops and trade are refused (our choice).

**A limit on holding the key** (our rule, off: `KeyHoldSeconds` is 0). Set from 30 to 3600, the key is for the seal and does not stay in a bag: after that long
it goes back to the boss's place, with a warning 30 s before, and the same character cannot take it again for as long. After three such times in bags, all holders together, without
the seal, nobody takes it for as long. At the server's run speed (about 6 m a
second) 180 s is about 1 km, there and back on a ground 500 m across. No map ships: an operator picks the number for its ground.

The key is a cell of the bag in memory, never a row ([dungeon-pieces.md](../dungeons/dungeon-pieces.md), P2), and there is one at a time for a kingdom. It goes to the
bag of who kills the boss. Only a player of that kingdom can pick it up, and only its own seal takes it; the server checks both. If its holder leaves the ground
(a fall, a logout, sent away) or drops it, it lies at the boss's place until one of the kingdom takes it, so it cannot be lost and the boss comes once.

## 2. Rules always on (our choice)

Each says why it has no off switch.

- **Level** is asked at each sign-up, at each login into the war and at the gate; who is outside the war's levels is sent where he came from. A level gained on
  the grounds changes nothing until the war ends: he stays, and counts as the level he signed up with (so a login sends home only one now under `MinLevel`). *Why: the war's limits must hold for all of it.*
- A victim counts at least 1 in a war that is open to his level, whatever the table says. *Why: a war where falls count nothing may never end by points.*
- The same killer and victim count again only after `SameVictimSeconds` (300); before that the kill counts 0. *Why: a guard against fed points.*
- **One character of each account.** The account is bound at the sign-up and kept until the war ends; the check, the place and the sign-up are one step of
  the tick. *Why: one person, one fighter.*
- Duels, private shops and trade are refused on the grounds. *Why: none of them may stand in the way of a fight or hide a fighter in it.*
- **Every round has a time limit:** access 15 min, round one 20 min, round two 20 min (no public source), boss 10 min (wiki). *Why: every war ends.*
  At the end of the access time a kingdom whose gate is shut is out. At the end of round one the kingdom with the fewest points goes out; of round two the one
  with the most wins. Between equal scores, the one that reached it first is ahead (with no points at all, the one with more fighters present, then the order
  Shinsoo, Chunjo, Jinno; no public source); a round two with 0 to 0 has no winner.
- Points count, and players of the Holy Land can hit each other, only once every gate has opened or the access time is over. *Why: nobody loses a round
  before he can be in it.*

## 3. Few, uneven, many

- **A kingdom with nobody** signed up is left out. With two kingdoms there is no round one. With one the war is called off: no bonus.
- **A kingdom that empties** during a round (all fallen three times or gone) is out at once. Somebody away with a place kept for him (`AwayMinutes`) still
  keeps his kingdom in, but counts for no tie-break, which looks at who is present. the round, or the war, goes on with what is left.
- **A place is given back** (our choice): who is away from the grounds for 10 minutes (`AwayMinutes`) loses his place to the next one. His account stays
  bound to him with the falls he has used; he comes back in if there is room, else he is told and stays home. Who had reached the Holy Land comes back there,
  though his kingdom's gate is open. Who stands idle on a ground keeps his place
  for now: open, to settle with the measurements (KW-8).
- **Uneven kingdoms** are not evened: no page does it. Each kingdom has the same limit, `Places`, 100 (our choice): three of them are the 300 of the measurement below.
- **A server that stops:** the war is lost, nobody gets a bonus, everybody logs in where he came from (the saved position is the way out, as in a dungeon).
  A bonus already won stays.
- **The load.** The quiz measurement ([quiz-event.md](../events/quiz-event.md)) is the only start: 200 players all in view, walking, about 5 MB/s in all and 25 KB/s each;
  what is sent grows about with the square of those in view, so 300 on one spot would be near 11 MB/s by walking alone. A war adds blows, skills, damage
  numbers, monsters and falls, none measured. Every mass move (the gate, the removals, the end) is 20 players a tick, as the quiz does.
  The quiz measured walking, not fighting.
  **To measure (KW-8) before the event is switched on for players:** 300 players in one view fighting with skills, the tick (median and longest) and the bytes;
  100 moved through a gate with their reconnections; round two's monsters appearing with both kingdoms there. `Places` went from 66 to 100 once
  300 players, 100 a kingdom, were measured ([quiet hour](../../reports/2026-12-30-quiet-hour.md)): the tick stands it. That fight is Sword Spin only, and no real client
  was tried.

**How to run it**, on a quiet machine, from `src` (it starts its own server on 127.0.0.1, with a temporary database, and stops it at the end):

```bash
dotnet run -c Release --project Tools/Pallasite.LoadTest -- war --bots 300
```

Options: `--ground-monsters` (500 a ground), `--land-monsters` (200), `--fight-seconds` (60; round two runs half as long), `--idle-seconds` (15), `--ramp`
(10 logins a second). It prints one row for each step: the tick (p50, p95, p99, longest), the bytes the server sent, in all and a tick, the memory
allocated a tick and the GC pauses.

| Row | What it measures |
|---|---|
| `open` | a full ground opening, one a tick |
| `enter` | the sign-up, 5 a step of the tick, with the reconnections |
| `idle` | everybody holding a place and doing nothing: what a held place costs |
| `gates` | the three gates at once: everybody moved to the Holy Land, 20 a tick, with the reconnections |
| `fight` | everybody in one view, one step and one Sword Spin with up to 5 hits about every second, falls and standing up |
| `round2` | round one ends: one kingdom moved away and round two's monsters appear, the other two fighting on |

The command ends with an error if a bot misses a step or the server logs one. The sign-up, the gates and the end of round one are asked of the server
directly (no walk to the Battle Administrator, no key); the fight and the warps are the client's packets. A small run (`--bots 30`) shows that it
works and says nothing about the 300.

**Which way each number leans.** Heavier than a real war: the three gates open at once, and everybody stands in one view. Lighter: the fight is Sword Spin
only, with a small fixed hit, so its bytes and its tick are the least that a fight with every class's skills costs. A `fight` row near the limit is a no.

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
| Restart protection | the protection after standing up, which his own blow or skill ends (`EndReviveProtection`) |
| Who may hit whom (`PvpManager.CanAttack`) | one more rule, asked first, as the arenas' is (`MatchRules.MayHit`): other kingdoms only, nobody protected, nobody before the fighting begins. No second path |
| Guild wars | score lines to those who fight; travel refused near an enemy is already there |
| Arenas | everybody checked (alive, no window, no duel) in one step of the tick before being moved |
| Server flags | the bonus and its end time, one flag a kingdom, kept over a restart |

**New:** the war's states and score; the kingdom bonus in the experience and drop rates.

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
run one: the rounds advance by themselves.

The command is for the operator group and the groups the operator gives it to. Each use is logged: who, when, which, and the state of the war before and after.
`close` and `stop` in the middle of a move take effect at the next tick, like any other change. Who signed up before `close` may still come back. Staff do not
sign up; watching a war unseen (no hit given or taken, no place, no key) is left for later.

## 8. The operator's data

No map, monster table or item ships. The operator gives, in `kingdom-war.json` in the data folder and checked at the start:

- the Administrator's number;
- for each kingdom, its access ground: map, entry, the monsters and where (left out: the map's own regen files, with their counts and times), the boss,
  the seal; three maps or three corners of one;
- the Holy Land: map (the wiki names three lands, ice, fire and desert: the operator picks one per file), each kingdom's start, round two's monsters, places
  and time to come back (the Ice Land page of 2022 gives 90 s), the last boss;
- the key's item number, which no drop, shop or quest may give.

The maps are listed in `Game:Maps:Closed`, so nobody walks or warps into them; none is a map a kingdom starts on or a dungeon's, and the Holy Land has a map
of its own. Three access grounds on one map need no distance between them: each is played on its own copy.

## 9. Pieces, each able to go in alone

Each rule of section 2 gets a headless test with one bot that must be refused and one that must not, in its piece; so does a bonus given twice.

| # | Piece | E2E |
|---|---|---|
| KW-1 | The file, its checks and the settings, off | unit tests: a wrong file stops the start |
| KW-2 | Call, sign-up, access copies, levels and accounts, stop; refusals on the grounds | two kingdoms sign up and are sent home by `stop` |
| KW-3 | Access ground: monsters, boss, key, seal, the gate and the move, the access time limit | a key opens the gate and only that kingdom moves; a gate still shut at the time puts its kingdom out |
| KW-4 | Holy Land: who may hit whom, falls and standing up, protection, three falls; a fall at a logout follows the war's rule, not the realm's | falls counted; a relogin keeps them |
| KW-5 | Points and round one, with its time limit and the few-kingdom cases | the weakest goes out at the target and at the time |
| KW-6 | Round two, last boss, end | a winner kills the boss; a boss left alive gives nothing |
| KW-7 | The kingdom bonus, kept over a restart | experience and drop with and without it |
| KW-8 | Load: the measurements of section 3, the tick in which a full ground opens, and an idle player who holds a place; before the event is switched on | the `war` run of the load test (section 3); to be run on a quiet machine |
