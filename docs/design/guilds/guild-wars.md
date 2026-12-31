# Guild wars (S2-32)

Two guilds fight each other in the open world for a fixed time; the guild that took more points wins and moves up the
ladder. This is the same idea as the original's field war. The arena war and the flag war are fought on maps of their own
([guild-war-maps.md](guild-war-maps.md)); the bets of yang are written down under "Later" and are not built. This document also covers what was left of S2-07: a guild at war
cannot invite, and a player who blocks guild invites cannot be invited.

All of it is decided by the server. The client only sends two chat commands and shows what the server tells it.

## Words

- **Declaring guild** and **target guild**: the guild whose leader declared, and the one that was asked.
- **Open war**: a war that waits to start (`Waiting`) or runs (`OnWar`). A guild is in at most one open war.
- **At war**: a guild with an open war. It cannot invite or take in members, and its leader cannot disband it.
- **A declaration** (`Declared`) holds nothing: a guild may have any number of declarations waiting for its answer, but
  only one of its own that waits for an answer. The guild is "at war" only when one is accepted.

## The flow

1. **Declare.** Only the leader of a guild. The client sends the chat command `/war <guild name> <type>` (the window
   of the guild page). Type 0 is the field war, 1 the arena war and 2 the flag war. Types 1 and 2 need
   `WarMapsEnabled` and their map (`WarArenaMap`, `WarFlagMap`) set and served; otherwise, as for any other type, the
   declaration is refused with a text. The checks, in this order, each refusal a text in the chat and nothing else happens:
   0. the player's commands are a few seconds apart (`WarCommandSeconds`);
   1. the player is in a guild and is its leader (checked from the guild the server holds in memory first, then by the
      database);
   2. the guild is not at war, and has no declaration of its own waiting for an answer;
   3. the target guild exists and is not the player's own, and is not at war;
   4. nothing is declared between the two (in either direction), and the pair is not cooling down (see
      `DeclareCooldownMinutes`);
   5. the declaring guild can fight: at least `WarMinMembers` members and ladder points above zero;
   6. the target guild can fight (the same, said with the target's name);
   7. the target's leader is online;
   8. the target is asked by fewer than `WarMaxAsked` guilds at the moment.
   The declaration is written (state `Declared`, with its end time), the declaring leader gets a war packet with state
   *send declare*, the target's leader gets one with state *receive declare*, and the client opens its question window.
   The target guild's other members are told nothing.
2. **Accept.** The target's leader answers the question with the same command, `/war <declaring guild name>`: the
   client sends it when the window's accept button is pressed. The server checks again that the declaration still
   exists and has not run out, that neither guild is in another open war, and that both guilds can still fight (members
   and ladder). If something fails the declaration is dropped and both leaders are told why. If all holds the war
   becomes `Waiting`, with the time it starts (`WarStartSeconds` from now), and both guilds are told the minute it
   begins (a text with the seconds).
3. **Refuse.** The target's leader sends `/nowar <declaring guild name>`. The declaration is dropped, the declaring
   leader is told, and the pair cools down. Only the target can refuse; the declaring leader has no command to take it
   back (it runs out by itself after `DeclarationMinutes`, then the pair cools down too).
4. **Start.** When the start time comes the server checks the two guilds once more (they exist, both have
   `WarMinMembers` members). If not, the war is cancelled and both guilds are told. Otherwise the war is `OnWar`,
   with the end time at start plus `WarSeconds`, both scores at zero. Every online member of both guilds gets the war
   packet with state *on war* and a text; the name of the enemy guild is sent first so the client can show it.
5. **Points.** While the war runs, when a member of one guild kills a member of the other, the killer's guild gets as
   many points as the level of the victim. A player the same guild killed a moment ago (within `RepeatKillMinutes`)
   gives half the level the second time and nothing from the third time on; the kill is a war kill all the same. After
   the end time nothing counts: the war leaves the list of running pairs when the time is up, before the end is written. The killer and the victim must both be in the world on this core and the
   victim must die from that hit. Kills inside a safe zone cannot happen (nobody can hit there). Both guilds get the
   war point packet with the new total of the guild that scored. A death by a monster, a duel or a fall gives nothing.
6. **End.** At the end time the guild with more points wins; equal points is a draw. Ladder points move (below),
   the win/draw/loss counts of both guilds move, the war is marked ended with its result, and both guilds' online
   members get the war packet with state *end* and a text with the result and the final points. After the end the
   pair can fight again only after `DeclareCooldownMinutes`.
7. **Ladder.** The ladder moves only for a real fight: the winning guild must have killed at least `LadderMinKills`
   different players in the war. Below that the war counts as won (the win and loss counts move, the texts say so) and
   the ladder points stay as they were. Then the winner gains 5 % of the loser's ladder points, the loser loses 7 % of its own (never below zero);
   rounded down. If the same two guilds ended a war between them in the last 12 hours, the winner's gain is halved.
   A draw changes no points and adds one draw to both guilds.
8. **Players seeing it.** While a war runs every online player receives the pair in the war list packet, so the
   names of the two guilds show as enemies; at the end the pair goes out in the end list. A player who logs in gets the
   list of running wars, and the members of a guild at war get the state, the enemy's name and both scores.

## Who may hit whom

`PvpManager.CanAttack` decides for every hit, melee, ranged, skill and push. A war adds one rule: a player may hit a
player of the guild it is `OnWar` with, in any empire, party or duel state. It does not override:

- a safe zone (the zone check comes first, as it does now);
- the same player or a dead player.

A party between two guilds at war: the enemy rule comes first, so the party does not protect its members from each
other (as in the original). Nothing is dissolved. A duel between enemies works like any duel and a death in it is a
duel death, which gives no war point. A kill in a war is not a murder, so it costs no alignment (the original's
rule for a death in a guild war).

## Invites (S2-07)

- A guild that is `OnWar` or `Waiting` cannot invite, and a player who is invited to such a guild cannot accept: the
  same refusal at both steps ("the guild is at war"), after the penalty and full-guild checks.
- A player whose block mode has the guild invite bit set (the options window) cannot be invited: the inviter is told
  "the player refuses guild invites". It is checked right after the quest check and before the permission check, the
  original's order, and nothing is shown to the invited player.

## Disbanding

The leader's disband at the guild manager is refused while the guild is at war (waiting or running), with a text; a
guild that only has declarations can be disbanded, and its declarations go with it (the rows cascade, and the server
forgets them). The check is in the
database transaction that removes the guild (`TryDisbandGuildAsync`), so a second core cannot slip past it. The staff
command that deletes a guild still works: it ends the war as a draw with no ladder change and tells the other guild.

## Persistence

Table `GuildWars`: id, the two guild ids (lower id first), type, state (`Declared`, `Waiting`, `OnWar`, `Ended`, and
`Dropped` for a declaration that did not become a war, kept only until the pair's wait is over), `DeclaredAt`,
`ExpiresAt` (declaration), `StartsAt`, `EndsAt`, `EndedAt`, the two scores, the two counts of kills of different players, the result of an ended war
(winner id or none), and a foreign key with cascade delete to both guilds. Guild gets `LadderPoints` (new guilds start
with `LadderStart`), `Wins`, `Draws` and `Losses`.

State changes (declare, accept, refuse, start, end) are one write each, made by an awaited call whose continuation runs
on the tick; the end is one transaction whose first statement marks the war ended only if it is still running (when no row
changes, the process writes nothing and reads the result), and then changes both guilds' numbers with relative updates,
so a crash leaves the war running or ended, never half and two processes never count a result twice. A guild is in one
war that waits or runs at a time: the accept takes the two guilds' rows first and checks the other wars in the same
transaction, so the database holds the rule and not only the memory of one process. A message of the shared cache that
says a war started is believed only when the war's row says it runs. Scores are kept in memory and written every ten seconds while they change, and with
the end; a crash loses at most ten seconds of points.

The tick reads only memory. At start the server loads every war that is not ended into memory (`GuildWars`).

## Packets

All on the guild packet: server to client GC `0x4B`, then the size (u16), then the sub header, as the other guild packets.

| Sub | Name | Body | Meaning |
|---|---|---|---|
| 15 (`0x0F`) | `GuildWarState` | self guild u32, enemy guild u32, type u8, state u8 | the war between the two changed state for this player's guild. State: 0 none, 1 send declare, 2 refuse, 3 receive declare, 4 wait start, 5 cancel, 6 on war, 7 end |
| 16 (`0x10`) | `GuildName` | (existing) guild id u32, name 12 bytes | sent before a state so the client knows the enemy's name |
| 17 (`0x11`) | `GuildWarList` | pairs of u32 (guild, guild) | enemies the client marks (to everybody online) |
| 18 (`0x12`) | `GuildWarEndList` | pairs of u32 | the pairs that stop being enemies |
| 19 (`0x13`) | `GuildWarPoint` | gaining guild u32, other guild u32, points i32 | the new total of the gaining guild |

Client to server: the chat commands `/war <guild name> [type]` and `/nowar <guild name>` (CG chat). No new client packet.
This matches the original's packet that carries the war state (`TPacketGCGuildWar`: two guild ids, the type, the state)
and its point packet; each has a byte-for-byte test in `Tests/Core.Tests`.

## Cases

| Case | What happens |
|---|---|
| A member logs out in a war | nothing for the war; the score stays; at login the player gets the war state and scores |
| A member warps to another map | the war goes on; the enemy rule works wherever hitting is allowed; safe zones still protect |
| The leader disbands during `Waiting` or `OnWar` | refused with a text. The staff delete removes the war with the guild: no result, no ladder change, and the other guild is told |
| The leader disbands with only a declaration | allowed; the declaration goes with the guild |
| The leader changes (transfer) during a war | the war goes on; the new leader answers the commands; a `Declared` war keeps its two guilds |
| A guild falls under `WarMinMembers` during a war | the war goes on; the check is at declare, accept and start only (as in the original) |
| A guild falls under `WarMinMembers` while `Waiting` | the start check cancels the war |
| A member of a guild at war is invited | refused at the invite and at the accept ("the guild is at war") |
| A player in the safe zone is chased by an enemy | nobody can hit in the zone; the war does not change that |
| Enemies in the same party | the enemy rule wins; they can hit each other; the party stays |
| Enemies in a duel | the duel works as usual; its death gives no war point |
| A killer and victim of a war are of the same empire | allowed; a war kill is no murder |
| Server restart while `Declared` | the declaration is loaded and still answerable until `ExpiresAt`, then dropped |
| Server restart while `Waiting` | loaded; if `StartsAt` passed it starts at once with `EndsAt` kept (the end time does not move) |
| Server restart while `OnWar` | loaded with the scores of the last write; ends at `EndsAt`; if that passed it ends at load |
| Two core processes | the rows are shared through the database, the disband check is in the database. Telling the other core's players is the guild follow-up work: the war manager tells the other processes itself (a message of the shared cache for each step), so their players see it too. The opponent's leader must be online, on any process, to declare |
| Declare spam | the pair cools down after a refusal, a run-out or an end (`DeclareCooldownMinutes`), read from the rows (the end time of the last ended or dropped war of the pair), so a restart or another process does not forget it; one player's commands are `WarCommandSeconds` apart; a guild is asked by at most `WarMaxAsked` others at once |
| The same kill scored twice | the point comes from the death event, once per death (the dead cannot be hit again) |

## Settings (`Game:Guild`)

| Setting | Default | Meaning |
|---|---|---|
| `WarMinMembers` | 8 | members a guild needs to declare, accept and start |
| `WarSeconds` | 1800 | how long a war runs |
| `WarStartSeconds` | 60 | wait between the accept and the start |
| `WarMapsEnabled` | on | wars on maps of their own ([guild-war-maps.md](guild-war-maps.md)) |
| `WarArenaMap` | empty | the map of the arena war; empty: none |
| `WarFlagMap` | empty | the map of the flag war; empty: none |
| `WarFlagScore` | 10 | flags brought home that win the flag war |
| `WarMapReadySeconds` | 180 | from the accept of such a war to the copy of its map |
| `WarArenaKills` | 100 | points that win the arena war |
| `WarMapStopHours` | 48 | such a war ends by its score after this |
| `WarMapMaxCopies` | 16 | copies of war maps at once |
| `DeclarationMinutes` | 5 | how long a declaration waits for the answer |
| `DeclareCooldownMinutes` | 10 | wait before the same pair can declare again after a refusal, run-out or end |
| `LadderStart` | 1000 | ladder points of a new guild (and of the guilds that exist when this ships) |
| `LadderRepeatHours` | 12 | hours in which a repeat of the same pair gives the winner half the gain |
| `LadderMinKills` | 5 | kills of different players the winner needs for the ladder to move (the war is won either way) |
| `RepeatKillMinutes` | 5 | window in which the same victim killed again by the same guild gives half, then nothing |
| `WarMaxAsked` | 3 | guilds that can ask one guild for a war at the same time |
| `WarCommandSeconds` | 3 | seconds between two `/war` or `/nowar` commands of one player |

## Numbers chosen here

The numbers of the original that this document keeps: 8 members, 30 minutes, 5 % and 7 % of the loser's ladder
points, half gain within 12 hours, the points of a kill equal to the victim's level, a draw changing no ladder point.
The ones chosen for this server: the 60 seconds before the start (the original is 5 or 60 depending on the region; 60
lets both guilds gather), the declaration running out after 5 minutes (the original waits for ever, which locks a
guild until the other answers), the 10 minute cooldown (the original has none and its question window can be spammed),
the starting ladder of 1000 (the original starts at zero and a guild could not fight until something gave it points),
and refusing the disband during a war (the original lets it go).

## Later (not built)

- Bets of yang between guilds (the guild's yang is already stored).
- Bets from spectators.
- The ranking window of the ladder.
- Hunting during a field war: in the original, monsters drop nothing for the members while their guild is in a field
  war. It is not built here: the drop rules would need to know the war, and it hurts a guild that fights for the ladder.

## What only the real client can confirm

Seen with a real client on 31 December 2026: a war of each of the three kinds, to its end. Not tried yet: a war ended by time or by
a draw, and mounts and watchers in a war. The points below stay open until each is noted as seen.

- That `/war <name> <type>` and `/nowar <name>` are what the buttons send (read from the client's own scripts).
- That the war list packet marks the enemy's names and lets the client attack, and the end list undoes it.
- That the point packet updates the score window.
