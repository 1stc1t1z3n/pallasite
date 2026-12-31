# Guild wars on maps of their own: the arena and the flag war

State: **built up to WM-7**; the load measurement (WM-8) is open. It adds to [guild-wars.md](guild-wars.md) (the field war, built). "No public source, our choice" is meant for every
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
| Arena | 1 | 110 | built (`WarArenaMap`) |
| Flag | 2 | 111 | built (`WarFlagMap`) |

Shield, annihilation, time attack, rounds, other score limits and bets: not built.

The map wars stand behind the option `Game:Guild:WarMapsEnabled`, **on** by default. The arena war also needs its map (`WarArenaMap`, a map this
realm serves): without it the server starts as usual and refuses a declaration of that kind with a sentence.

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
- Several wars run at once, each on its own copy, up to `WarMapMaxCopies` (16 by default, our choice). A war that finds no copy free when its
  grounds are due is cancelled, and the members are told that no war ground was free.

Places, in metres of the map:

| Map | Guild with the lower number | The other | Watchers |
|---|---|---|---|
| 110 | 48, 52 | 183, 206 | 141, 117 |
| 111 | 68, 69 | 171, 182 | 122, 131 |

The question is a line of the quest page, and its click asks yes or no. The copy and the places are in the memory of the process that serves the
map, so for now only members on that process are asked and go in; a later step lifts that.

## 4. Score and end

- A kill of the enemy guild is 1 point, also the same victim again. Kills outside the copy give no point.
- The arena goes to 100 (German and Portuguese pages), the flag war to 10 (Portuguese page). The players have no time limit; after 48 h a safety
  stop decides by the score. Both limits and the stop are options.
- While the war runs the two guilds are enemies everywhere.
- At the end the winner is told and nothing more scores; 10 s later everybody goes back to where he said yes, and the copy closes.

### A side with nobody

Looked at from 1 min after the start, each second. Present is a member who came in to fight, also while he lies dead, until he is taken out; not an
unseen member of the staff, and not a watcher. The side with nobody on the map is told that the war ends in 1 min
unless somebody **of that side** comes. Then: less than 5 min since the start, a draw; later, the side with people wins; both sides empty, the
higher score wins and equal scores are a draw. No war is won by score in its first 30 s.

### Prize

The winner gains 5 % of the loser's ladder points and the loser loses 7 % of its own, rounded down, never below zero. The gain is halved when the
same two guilds ended a war in the last 12 h (kept in the database). A draw changes nothing but the record. No yang.

## 5. On the map

- A death: "here" at once in the arena, after 2 s in the flag war (WM-7); "town" is the own side's place, after 7 s. Full HP and SP, 5 s of protection.
  No answer for 3 min: off the map, with half the HP, to the start of his kingdom. No loss of experience, items or alignment.
- He may come back while the war runs. One who logs out inside is put where he was before he entered.
- Nothing more is refused than what the server already refuses in a fight: potions, mounts and polymorph stay. No private shop is opened there.
- Parties stay as they are; members of the two guilds in one party still hit each other.

## 6. Watchers

- From the Battle Bailiff: 11001 (Shinsoo), 11003 (Chunjo) and 11005 (Jinno), the same number in the first and the second town of a kingdom (numbers:
  no public source). His places are the realm's data (public source: the Battle Bailiff page). He offers a list of the arena and flag wars that have
  started, 8 a page with a "More" line (our choice, no public source). No level, price or limit in the classic rule; an option caps the watchers of one copy, 100 by default.
  Members of the two guilds may watch too.
- A watcher walks and sees. Nobody sees him, and watchers do not see each other. No attack, skill, item, drop, trade, storage or friend request.
- His ordinary lines and shouts are read only by watchers of the same war (our choice: he sees both sides). Whispers to the people inside are
  refused for as long as he watches, and so are party and guild lines. His whispers to people who are not on the war's map go out
  as usual. Decided on 2026-12-28 (our choice, no public source).
- `/war_leave` takes him back to where he asked, and so does `/observer_exit`, which the client's own exit button sends. Decided on 2026-12-29 (our choice, no public source).
- His client is told once, at his entry and before the state and the numbers, that it watches: the command line `ObserverMode 1` of `TPacketGCChat`.
  No line at leaving: the way out is a warp. Nothing for staff who watch with `/invisible`. Decided on 2026-12-29 (our choice, no public source).
- He leaves his party when he goes in, and his guild skill effects end. Decided on 2026-12-28 (our choice, no public source).
- A logout on the map puts him where he asked.
- One character waits 10 seconds between two entries at the Battle Bailiff. Decided on 2026-12-28 (our choice, no public source).
- To his friends and to his spouse he is online, and the staff may look at what he wears. The Wedding Ring is refused both ways, and no answer says
  where he is.
- Staff may see who watches, for moderation: `/war_watchers` on the war's map, or `/war_watchers <guild>` from anywhere on the same process. It lists
  the names and levels; one whose staff rank is above who asks is counted and not named, and hidden staff are no watchers. It needs the permission
  `war_watchers` and is in the command log. A guild named whose war with a map is not found on this process gets a line saying so. Our choice, no public source.

## 7. The numbers of members

Two command lines of the chat packet (`TPacketGCChat`, command type), no new packet:

- `ObserverCount <watchers>`
- `WarUC <guild A> <count A> <guild B> <count B> <watchers>`, A the guild with the lower number.

The count of a side is the different people who took part since the start; the watchers are those there now. A hidden member of the staff is in
neither, so the numbers tell nothing of him. The one who comes in gets both lines;
the others on the map get them when a number changes, at an entry or a leaving (a fighter's leaving changes none, a watcher's does). On entry he also gets the state, both scores and the list, as at login. Nothing of this in a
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

A kill gives no point in the flag war: the score counts flags only (public source: the English Guild War Area (Flag) page).

Decided on 2026-12-29 (our choice, no public source):

- Each flag stands on the same spot as its base, the landing place of its side.
- A carrier who brings his own flag to his base puts it back; no point.
- After a point both flags are off the map for the 10 s, also the one the other side was carrying.
- "A warp" is any way off the map, and a copy that closes: the flag is left where the carrier was. When the war ends, by any road, nobody carries and
  no flag or base stands.
- Mounts, polymorph, dash skills and potions do not make a carrier drop the flag (section 5 refuses none of them); the speed stays held.
- The held 50 is the movement speed number, a share of the pace of the mount or form he is in: in the saddle or in another form a carrier goes at the
  pace that mount or form has at 50, faster than on foot.
- "Everybody" is everybody on the war's map, the watchers too.

## 9. Restart and processes

- A server that stops cancels the war: nothing is counted. A map war found in the database when the server starts is cancelled, so a crash cancels
  it too.
- The copy lives on the process that serves the map. A member on another process gets the question and is moved there by the warp that exists;
  if that is not simple, the way in is first for members on the same process and a later step lifts it.
- Load to measure: 2 x 100 fighters and 100 watchers.

**The process that serves the map is down.** A war that waits is cancelled by the others 10 s after it should have started. A war that already runs
ends as a draw after 10 minutes without it: the record only, no points and no prize. The row says when that process last ran the war, so one that
comes back late does not run a war the others ended. The clocks of the machines must agree: a difference near 10 minutes would end a healthy war
as a draw.

A leader counts as online on any process of the realm.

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

| Exists | Decided | What changes | Step |
|---|---|---|---|
| A declaration runs out (`DeclarationMinutes`) | it still does, for every kind, so no booking hangs for ever | nothing | WM-1 |
| A pair waits after a war (`DeclareCooldownMinutes`) | no wait for map wars; the field war keeps it | a map war neither waits nor makes one wait | WM-1 |
| The declaring owner is not asked at the accept | both owners online | the accept asks it | WM-1 |
| One start wait (`WarStartSeconds`, 60) | 180 s, then 60 s | map wars have the wait for the copy before it | WM-1 |
| A war that was running is loaded again at start | a map war found in the database at the server's start is cancelled, so a crash cancels it too | only map wars, and only by the process that serves the map | WM-1 |
| The ladder moves only with `LadderMinKills` different victims | not for map wars; the gain halved within 12 h is their rule | the end of a map war does not ask it | WM-3 |
| Every war kill in the world scores | only kills on the copy | the score asks where the kill was | WM-3 |
| A place keeps one who logs out, to come back into the copy | he logs in where he was before | the place ends at his logout | WM-2 |
| `World.Enter` takes a rider off and ends guild effects; copies refuse guild skills | mounts stay; guild skills work as in any war of the guild | the war copy keeps the horse, refuses no guild skill and ends no guild effect at entry; like the other affects, the guild's effects are saved with the seconds left and come back after a warp or a login while the guild that gave them has a war running (no public source) | WM-4 |
| A copy refuses leaving or breaking up a party | on a war map a party is left or broken up as outside | the war copy refuses neither | WM-4 |
| Kingdom languages scramble a line between kingdoms | between watchers as everywhere else | nothing, no special case | WM-6 |

## 11. Steps, one PR each

| Step | Size | Holds | E2E |
|---|---|---|---|
| WM-1 | M | The option (off); war type 1 in the declaration (2 waits for WM-7), the accept and the rows; the copy made after 180 s, the start 60 s later; cancel with no map and at a server's stop | two guilds declare and accept; a copy exists at its time; with no map the war is cancelled and both are told |
| WM-2 | M | The question, the way in and out, places, logout, everybody out at the end. Its acceptance says how members on another process get in | a member says yes and enters; another guild's player cannot; at the end both are back; who logs out logs in outside |
| WM-3 | M | Hits, score, limits, a side with nobody, the prize; the end of a war whose map's process is gone | two bots fight to the limit; an empty side ends the war |
| WM-4 | M | Death and revival, what is refused; the option turns on by default | a fallen member stands up at once or at his side's place, with no loss |
| WM-5 | S | The numbers of members; a byte case for each command line in `TPacketGCChat` | both sides read the two lines at entry, leaving and logout |
| WM-6 | M | Watching, built on the watching the staff already have | a watcher sees the fight, is not seen, cannot act, reads no fighter's whisper, leaves |
| WM-7 | M | The flag war: type 2; the movement check reads the carrier's held speed; a byte test for the effect fields | a flag is taken, carried home and counted |
| WM-8 | S | Load measurement | 2 x 100 fighters and 100 watchers, figures on this page |

All of it off while the realm's data has no map 110 or 111.

### Measuring the load (WM-8)

```bash
dotnet run -c Release --project Tools/Pallasite.LoadTest -- guildwar --watchers 100 --fight-seconds 180
```

Two guilds of 100 fight an arena war on a map the tool makes, all on one spot (heavier than a real war), and the watchers come in through a
monster that stands for the Battle Bailiff. A guild takes at most 70 members, 88 with its altar, so the tool writes the members straight
into the database. It prints one row for each step, as the kingdom war does.

Two runs on 2026-12-29 on a PC with 20 logical processors, the server (SQLite) and all the bots on it: 200 fighters, 100 watchers, 180 s of
fight, one run after the other. The first has the code where the war's database calls first left the tick, the second the main branch of that
day. **The machine was not quiet:** other programs used 1 to 15 cores while they ran. The bytes sent and allocated are the same in both and can
be relied on; take the tick's times as a sign, not as a limit.

| | first | second |
|---|---|---|
| Fight: sent | 2.61 MB/s | 2.62 MB/s |
| Fight: allocated, by the server and the bots together | 9.2 MB/s | 9.0 MB/s |
| Fight: tick p50 / p95 / p99 | 0.66 / 1.98 / 5.29 ms | 0.57 / 1.92 / 6.35 ms |
| Fight: longest tick | 98 ms | 36 ms |
| Fight: CPU of the process, of one core | 89 % | 77 % |
| Fight: GC pauses in all | 941 ms | 671 ms |
| Meeting on one spot: sent in all | 9.8 MB | 9.8 MB |

No fighter or watcher was disconnected. The longest tick of the first run fell 0.6 s into the fight, when 200 fighters strike at once: no GC
pause and no database call beside it, and the tick's thread used 63 ms of processor. In most of the other ticks over 20 ms the thread used
almost none, so it was waiting; the load of the other programs is the likely reason, which these runs do not prove. A run before these two had
one tick of 182 ms, not seen again and not explained. Not measured on MySQL.
