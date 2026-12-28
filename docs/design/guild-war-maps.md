# Guild wars on maps of their own: the arena and the flag war

State: **decided, not built**. It adds to [guild-wars.md](guild-wars.md) (the field war, built). "No public source, our choice" is meant for every
rule below that names no page.

Pages (Gameforge wikis): German [Gilde](https://de-wiki.metin2.gameforge.com/index.php/Gilde),
[Arenakrieg](https://de-wiki.metin2.gameforge.com/index.php/Gildenkrieg-Gel%C3%A4nde_(Arenakrieg)) and
[Flaggenkrieg](https://de-wiki.metin2.gameforge.com/index.php/Gildenkrieg-Gel%C3%A4nde_(Flaggenkrieg)); Portuguese
[Líder de Guild](https://pt-wiki.metin2.gameforge.com/index.php/L%C3%ADder_de_Guild); English [Guilds](https://en-wiki.metin2.gameforge.com/index.php/Guilds),
[Guild War Area (Flag)](https://en-wiki.metin2.gameforge.com/index.php/Guild_War_Area_(Flag)) and
[Battle Bailiff](https://en-wiki.metin2.gameforge.com/index.php/Battle_Bailiff).

## 1. Kinds

| Kind | Type | Map | State |
|---|---|---|---|
| Field | 0 | the world | built |
| Arena | 1 | 110 | to build |
| Flag | 2 | 111 | to build, the last step but one |

Shield, annihilation, time attack, rounds, other score limits and bets: not built.

## 2. Declaring

- Only the owner of a guild declares, and the other owner accepts by declaring back. The type of the first declaration counts.
- At least 8 members in each guild (Portuguese and German pages), ladder points above zero, neither guild in a war or booked for one, both
  owners online. All of it is asked again at the start. No price and no level.
- No member needs a fighter's right.
- While any war runs, nobody joins or leaves either guild and nobody is dismissed.

## 3. The start and the way in

- 180 s after the acceptance the copy of the map is made and both guilds are told; 60 s later the war starts. Nobody enters before.
- From the start, and as long as the war runs, every member online is asked by a yes or no question that stays, also at login and after having
  left. It is not offered to one in a dungeon, a copy, a match, a duel or another war. Fighters need no NPC.
- Several wars run at once, each on its own copy.

Places, in metres of the map:

| Map | Guild with the lower number | The other | Watchers |
|---|---|---|---|
| 110 | 48, 52 | 183, 206 | 141, 117 |
| 111 | 68, 69 | 171, 182 | 122, 131 |

## 4. Score and end

- A kill of the enemy guild is 1 point, also the same victim again. Kills outside the copy give no point.
- The arena goes to 100 (German and Portuguese pages), the flag war to 10 (Portuguese page). The players have no time limit; after 48 h a safety
  stop decides by the score. Both limits and the stop are options.
- While the war runs the two guilds are enemies everywhere.
- At the end the winner is told and nothing more scores; 10 s later everybody goes back to where he said yes, and the copy closes.

### A side with nobody

Looked at from 1 min after the start, every 10 s and whenever a fighter leaves. The side with nobody on the map is told that the war ends in 1 min
unless somebody **of that side** comes. Then: less than 5 min since the start, a draw; later, the side with people wins; both sides empty, the
higher score wins and equal scores are a draw. No war is won by score in its first 30 s.

### Prize

The winner gains 5 % of the loser's ladder points and the loser loses 7 % of its own, rounded down, never below zero. The gain is halved when the
same two guilds ended a war in the last 12 h (kept in the database). A draw changes nothing but the record. No yang.

## 5. On the map

- A death: "here" at once in the arena, after 2 s in the flag war; "town" is the own side's place, after 7 s. Full HP and SP, 5 s of protection.
  No answer for 3 min: off the map, with half the HP, to the start of his kingdom. No loss of experience, items or alignment.
- He may come back while the war runs. One who logs out inside is put where he was before he entered.
- Nothing more is refused than what the server already refuses in a fight: potions, mounts and polymorph stay. No private shop is opened there.
- Parties stay as they are; members of the two guilds in one party still hit each other.

## 6. Watchers

- From the Battle Bailiff: 11001 (Shinsoo), 11003 (Chunjo) and 11005 (Jinno), the same number in the first and the second town of a kingdom (numbers:
  no public source). His places are the realm's data (public source: the Battle Bailiff page). He offers a list of the arena and flag wars that have
  started. No level, price or limit in the classic rule; an option caps the watchers of one copy, 100 by default.
  Members of the two guilds may watch too.
- A watcher walks and sees. Nobody sees him, and watchers do not see each other. No attack, skill, item, drop, trade, storage or friend request.
- His ordinary lines and shouts are read only by watchers of the same war (our choice: he sees both sides). Whispers to the people inside are
  refused for as long as he watches, and so are party and guild lines.
- `/war_leave` takes him back to where he asked.

## 7. The numbers of members

Two command lines of the chat packet (`TPacketGCChat`, command type), no new packet:

- `ObserverCount <watchers>`
- `WarUC <guild A> <count A> <guild B> <count B> <watchers>`, A the guild with the lower number.

The count of a side is the different people who took part since the start; the watchers are those there now. Sent to everybody on the map at each
entry and leaving, the one who comes in included. On entry he also gets the state, both scores and the list, as at login. Nothing of this in a
field war.

## 8. The flag war

- Each side has a flag and a base at its landing place, NPCs that stand still, one of each: flag 20035 for the guild with the lower number, 20036
  for the other, base 20038 for both (no public source). While a flag is carried its NPC is gone from the map.
- A carrier is shown to everybody by an effect in the two effect fields of `TPacketGCCharacterAdd` and `TPacketGCCharacterUpdate`: effect 36
  (second field, value 8) for the flag 20035, effect 37 (second field, value 16) for the flag 20036. It says whose flag it is, not the carrier's
  side. The carrier gets an affect of type 222 while he carries, which holds the speed; it is never saved and shows no clock (no public source). A living fighter within 5 m of the enemy's flag takes it by walking there (looked at
  every half second); his own only when it is away from its base. One flag each.
- The carrier's speed is held at 50 (English page), whatever he rides or drinks. When he dies or leaves, the flag stays where he was.
- Within 5 m of his own base with the enemy's flag: 1 point; his own flag need not be home. Both flags return after 10 s.
- Everybody is told at each taking and each point.

## 9. Restart and processes

- A server that stops cancels the war: nothing is counted.
- The copy lives on the process that serves the map. A member on another process gets the question and is moved there by the warp that exists;
  if that is not simple, the way in is first for members on the same process and a later step lifts it.
- Load to measure: 2 x 100 fighters and 100 watchers.

## 10. What it stands on

| Need | Already here |
|---|---|
| A map for each war | `Map.CopyOf`, `World.Enter`, `Place` |
| Entry and exit that survive a crash | a place saves the exit, never the copy |
| Everybody out at the end | a closing copy releases its places |
| Declaring, clock, score, ladder, rows | `GuildWars/` |
| Who may hit whom | `PvpManager.CanAttack` |
| Revival | `ICopyRules.PlayerDied`, `RestartRule`, the war grounds of the war of the kingdoms (`WarGroundRules`) |
| The question that stays | a quest letter and its dialog |
| Members neither leaving nor dismissed at war | built (S2-07) |

### Where the decisions meet what exists

| Exists | Decided | What changes |
|---|---|---|
| A declaration runs out (`DeclarationMinutes`) and a pair waits after a war (`DeclareCooldownMinutes`) | no wait | open: whether these two stay for the field war only, or go for every kind |
| The ladder moves only with `LadderMinKills` different victims | the prize as above | open: whether that rule holds for map wars |
| The declaring owner is not asked at the accept | both owners online | the accept asks it |
| One start wait (`WarStartSeconds`, 60) | 180 s, then 60 s | map wars have their own two waits |
| Every war kill in the world scores | only kills on the copy | the score asks where the kill was |
| A war that was running is loaded again at start | a stop cancels it | only for map wars, and only by the process that serves the map |
| A place keeps one who logs out, to come back into the copy | he logs in where he was before | the place ends at his logout |
| `World.Enter` takes a rider off and ends guild effects; copies refuse guild skills | potions, mounts and polymorph stay | the war copy keeps the horse; open: guild skills on the map |
| A copy refuses leaving or breaking up a party | parties stay | open: whether a party may be left on a war map |
| Kingdom languages scramble a line between kingdoms | watchers read watchers | open: whether a watcher of another kingdom reads in clear |

## 11. Steps, one PR each

| Step | Size | Holds | E2E |
|---|---|---|---|
| WM-1 | M | War types 1 and 2 in the declaration, the accept and the rows; the copy made after 180 s, the start 60 s later; cancel with no map and at a server's stop | two guilds declare and accept; a copy exists at its time; with no map the war is cancelled and both are told |
| WM-2 | M | The question, the way in and out, places, logout, everybody out at the end | a member says yes and enters; another guild's player cannot; at the end both are back; who logs out logs in outside |
| WM-3 | M | Hits, score, limits, a side with nobody, the prize | two bots fight to the limit; an empty side ends the war |
| WM-4 | M | Death and revival, what is refused | a fallen member stands up at once or at his side's place, with no loss |
| WM-5 | S | The numbers of members | both sides read the two lines at entry, leaving and logout |
| WM-6 | M | Watching | a watcher sees the fight, is not seen, cannot act, reads no fighter's whisper, leaves |
| WM-7 | M | The flag war | a flag is taken, carried home and counted |
| WM-8 | S | Load measurement | 2 x 100 fighters and 100 watchers, figures on this page |

All of it off while the realm's data has no map 110 or 111.
