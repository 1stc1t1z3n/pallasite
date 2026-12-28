# Hidden players and invisible staff (S2-54)

Status: built, the hidden player (S2-109) and the staff member who watches (S2-54). Both go through `PlayerEntity.Hidden`, asked through
`IsSeenBy(viewer)`: the hiding follows the affect with the stealth flag (himself and his party see him, and staff who watch), the watching
follows `/invisible` (`PlayerEntity.Invisible`). It is kept by the sending code
(`ShowEntity`/`HideEntity`, the broadcasts that name a vid, the character update, normal chat without the vid), by every handler that finds an
entity by a vid (`PlayerEntity.Known`), by the monsters' look and by the refusals of trade and private shop (`Reason.Hidden`).
A hit that lands on him (anything but poison and burning) ends the state before the damage goes out, and the state is not saved, so a warp or a
logout ends it.

Two states, never mixed:

- **Hidden:** a player whom others cannot see for some seconds. It is part of the fight (the stealth skill of the ninja, and
  an item that does the same).
- **Invisible:** a staff member who watches. It is not part of the game.

**Hiding is done by the server.** A client that gets the position of a hidden player and only does not draw it can be changed to
draw it. So whoever may not see a player gets no packet with that player's position, target or state.

## What is known of the original

| Known | Source |
|---|---|
| Stealth is a short buff on oneself, 16 to 52 seconds, once every 60 | [English wiki](https://en-wiki.metin2.gameforge.com/index.php/Stealth) |
| It is "temporary invisibility", and one can walk up to aggressive monsters unnoticed | [German wiki, Tarnung](https://de-wiki.metin2.gameforge.com/index.php/Tarnung) |
| Players do not see the ninja until he attacks | [OWiki](https://www.owiki.de/index.php/Metin2), written by fans |
| The item that hides makes monsters stop attacking; afterwards only the aggressive ones start again. It gives no bonus to the ambush | [German wiki, Weiße Flagge](https://de-wiki.metin2.gameforge.com/index.php/Wei%C3%9Fe_Flagge) |
| An invisible staff member is seen only by staff of the same rank or above | A [guide for private servers](https://metin2pserver.net/metin2-gm-commands-english), read only as a search summary: weak |

The public sources do not say whether the party sees a hidden player, nor what happens when he is hit. Those rules below are
**ours**, marked with (o).

---

## Who sees whom

| Seen by | Hidden player | Invisible staff member |
|---|---|---|
| himself | yes | yes |
| monsters, metins, NPCs | no: not noticed, and whoever was chasing him loses him | no |
| players, own empire or not | no | no |
| party, same map and in view | **yes** (o) | cannot be in a party |
| guild, friends (as people, not the list) | no | no |
| staff | with the state "invisible" on, yes (o) | same rank or above |
| party list | as always, with life | - |
| guild list | online | **offline** |
| friends list | online | **offline**, and no notice when the state goes on or off in the game |
| whisper to him | arrives | arrives, and the sender gets the answer of a player who is not in the game |
| minimap | follows from the rest: a client can only draw whom it knows | the same |
| private shop | cannot have one: opening is refused | the same |
| public counts of players | counted | not counted |

*Why the party sees a hidden player:* he can tell them where he is anyway, and a healer can go on doing the job.

## Hidden player

### What he may do
| Act | Rule |
|---|---|
| walk, run, use potions and items on himself, pick up | allowed, stays hidden |
| party, guild and shout chat, whisper | allowed, stays hidden |
| normal chat | allowed: people near read the name, but the packet goes without his VID, so no bubble shows the place |
| begin a trade, open a private shop, use an emote on somebody | refused with a text |

### What ends the state
| Cause | |
|---|---|
| time over, or cancelled by himself | |
| **his attack:** hit, shot or attack skill, also when it misses | The bonus for attacking from hiding is worked out first, then he appears, then the damage is sent |
| **a hit that lands on him** (o): an area skill, or a monster that strikes around itself | Whoever guesses the place deserves to find him. Otherwise there would be damage without a body |
| dispel, death, warp, leaving the game | |

Poison and burning do **not** end it (o). They go on doing damage, and whoever caused them gets no damage number while he is hidden.

### What others may do to him
- He cannot be chosen as target, attacked, shot, followed by an arrow, pushed, healed, traded with, invited or challenged by
  somebody who does not see him. **The server refuses by the same rule that decides who gets the packets**, so a client that still
  remembers his VID gains nothing.
- An area skill whose circle covers him hits him.
- Hits refused in the 2 seconds after he hides do not count as abuse: the client of the attacker had already swung.
- A duel, a guild war and the sharing of experience go on. He counts as present.

### Going in and out
- **In:** everybody who may no longer see him gets `RemoveCharacter`, and an empty target if he was the target. Monsters drop him
  as target.
- **Out:** everybody in view gets him again as a player who arrives. Aggressive monsters look again.
- `PlayerEntity.HideEntity` must **not** be used as it is: it also tells guild members that he is offline.

## The White Flag (70008)

A use of one flag hides him as the stealth skill does: the same affect flag, so everything above holds, his attack or a hit on him ends it, and it is not saved.

| Rule | From |
|---|---|
| unseen for some seconds; monsters stop, and only the aggressive ones take him up again | public wikis, German and English, "White Flag" |
| no bonus to the ambush | the German page (the server's bonus never came from being hidden) |
| 10 seconds, and 60 before the next flag: the second and first values of the item | ours: no public page gives a number, and the item's values carry no label |
| refused, and kept: already hidden, in a duel, a match, a guild or kingdom war, with a trade open, and for `Game:Portals:FightSeconds` after a hit between players | ours |

The monsters near forget what he did to them. The wait between two flags is saved with the character: a logout does not end it.

## After getting up
A player who gets up in place is **not** hidden: players see him, and the client shows him faded. For
`Game:Restart:ProtectSeconds` (5; 0 turns it off) no monster takes him as its target: not by sight, not by the hits he gave
before. His own hit, also a blocked one, or a skill he uses ends it at once; a step does not. Restarting in town gives none.
A hit the server refuses before it lands (on a corpse, inside a safe zone, out of reach, too soon) does not end it: only a hit
the server takes does. His death ends it too; the next restart in place gives a new one. It is never saved.

## Invisible staff member

1. `/invisible` turns it on and off. It needs its own permission, and each use goes to the GM command log.
2. **It is for watching.** Attacking, attack skills, blessing others, trading, picking up, dropping, private shop, normal chat,
   shout, party and duel are **refused with a text**. They do not end the state: an accident must not show the staff member in
   the middle of what is being watched.
3. Staff commands work. What they cause is seen; who caused it is not.
4. Nothing hurts him: hits, areas, poison. Monsters never notice him.
5. Turning it on ends trade, shop and duel, and leaves the party.
6. It lasts through a warp: on the new map he is invisible **before** anybody gets him. It ends on leaving the game.
7. His own whispers arrive with his name: writing to somebody shows him to that person, by choice.

Choices where the rules above say nothing (all ours):

- The rank is 2 for the operator group, 1 for any other permission group. Only staff see him, so a player without a group never does.
- It is refused to who is dead, when he is in a fight or a match of any kind, or in a dungeon with a party (nobody leaves a party inside one).
- A lost permission ends it at once, as a second `/invisible` would. While the permissions are being read the rank from before counts.
- No guild skill reaches him, and he is not counted as somebody in its reach. An invitation to a party that he sent before is answered as
  one whose inviter is gone. What he already has stays: effects run out as they would. While one of a married pair watches, the two count as
  apart, as the heart says: each keeps what his own lovers' items give, neither gets what the other's give, and no love points are gained
  side by side. A staff member who sees him can still choose him and cast a blessing on him.
- A refused act answers with a text; a whisper to him skips his blocks and costs the sender no chat tag.
- His friends see a logout and a login. A request for his friendship by name, a marriage proposal and the challenge of a guild war whose
  leader he is are answered as for somebody who is not in the game. His partner's ring says the same.
- The log of the staff commands has a line when it starts and one when it ends, also when leaving the game or a lost permission ends it.
  A warp that never arrives leaves no line of its end, also when the connection drops in the middle of it.
- `/view_equip` answers a staff member who does not see him as for a name nobody has.
- The count of players that `/who` and the management API give leaves him out; the list of who is online still has him, so nothing
  treats his character as offline.

**What he may send.** He looks, walks, whispers, uses the staff commands and his own storage and inventory windows, no more. One place
refuses the rest (`GameConnection.PassesWhileWatching`), so a packet added later is refused until somebody puts it on this list:

| Passes | |
|---|---|
| the connection | the handshake with the time, the pong, the client version, the hack check |
| walking | move, sit and stand |
| looking | choosing a target and asking about it |
| whisper | |
| his own windows | moving an item in his bag, the quick bar, putting into and taking from the storage, the mall checkout |
| chat | only a command line |

Of the commands that every player may use, only `logout`, `quit`, `phase_select`, `language` and `sort_bag` run (the storage's own lines
are read before them). Refused, among the rest: attacks and skills, guild skills and everything of the guild, party, trade, shops and the
market, NPCs and quests, using an item or an item on another, refining, raising a skill, friends, the lines of the build mode.

The test that walks over the packets sees the server's own handlers: packets that a plugin's listener takes are not in it. They are refused
all the same, since they are not on the list.

---

## What a client must never receive

For every player it may not see:

| Packet | Rule |
|---|---|
| `SpawnCharacter`, `CharacterInfo`, `CharacterUpdate` | not sent, also when it is the **viewer** who arrives |
| `CharacterMoveOut`, `SyncPositionOut`, `CharacterPosition` | not sent |
| `AttackBroadcast`, projectiles, `FlyTargeting` | not sent; his attack ends the state first |
| `SpecialEffect`, `DamageInfo` | not sent |
| `SetTarget` | empty once, then nothing |
| `ChatOutcoming` (normal chat) | VID 0 |
| `PartyLink` | only to the party, who sees him |
| `GuildMemberOnline` / `Offline`, `MessengerLogin` / `Logout` | hidden: unchanged. Invisible: he goes offline when the state begins and online when it ends, as a normal login and logout |
| `Pvp` | carries VIDs and no place: unchanged for the hidden; the invisible has no duel |
| what falls or disappears on the ground | sent as always: a hidden player who picks something up can be noticed |

An answer must not give him away either: a refused request about a hidden or invisible player gets **the same answer as one
about a VID that does not exist**.

## For the engineers

- **One question,** `Sees(viewer, subject)`, asked by sending and by acting. No second list of conditions anywhere.
- The lists of who is near stay as they are: they are about space, both sides have each other, and broadcasts walk them. The
  question is asked when something **about** a player is sent to one of them.
- With nobody hidden the cost is one check of a flag of the subject, before the loop and not inside it (rule 5).
- Monsters ask when they look for a target (`IsInAggressiveSight`, today with a TODO) and lose the target when the state begins.
- Two PRs: first the question and the hidden player; then the staff member. The first needs the security review.

---

## Cases for tests

A is the one with the state, B a player near, P in A's party, M an aggressive monster. "Nothing" means that the recorder of the
bot has no packet with A's VID after `RemoveCharacter`.

| # | Case | Expected |
|---|---|---|
| 1 | A hides, then walks for 10 s | B: `RemoveCharacter`, then nothing. P: the walk, as always |
| 2 | B arrives in view of A, who is already hidden | B: nothing |
| 3 | A's time ends | B gets A again, at the present place |
| 4 | B has A as target when A hides | B gets an empty target, and no life of A afterwards |
| 5 | B sends hit, shot, skill, push, target, trade, invite and duel with the VID he remembers | no effect, the same answer as for a VID that does not exist, no abuse counted within 2 s |
| 6 | A hits B from behind while hidden | bonus applied; B gets A back **before** the damage |
| 7 | A attacks and misses | visible |
| 8 | B uses an area skill over A | A is hurt and visible |
| 9 | A has B's poison and hides | life goes down; B gets no number; A stays hidden |
| 10 | M chases A, A hides | M lets go and returns; when A is visible again inside its sight, M attacks |
| 11 | M is not aggressive and was fighting A | lets go, does not start again by itself |
| 12 | A hides beside a guild member and a friend | the lists still say online |
| 13 | A speaks in normal chat | B reads the line, VID 0 |
| 14 | A opens a trade or a private shop | refused with a text, still hidden |
| 15 | A dies, warps, or is dispelled | state gone; after the warp everybody sees A |
| 16 | A picks up an item | B sees the item disappear, nothing of A |
| 17 | staff A turns on invisible | B: nothing; guild and friends: offline; the log has a line |
| 18 | B whispers to invisible A | A reads it; B gets "not in the game", the same bytes as for a name that is offline |
| 19 | invisible A tries to hit, trade, pick up, speak in normal chat | refused, still invisible |
| 20 | invisible A stands in an area skill and beside M | no damage, not noticed |
| 21 | invisible A warps | no client on the new map gets A, not even for one tick |
| 22 | staff C below, equal and above A | below: nothing. Equal and above: sees A |
| 23 | a normal player types `/invisible` | refused as any command without permission |
| 24 | benchmark: 100 players near, nobody hidden | no regression above 5 % |

## Decision for the owner

**Does the party see a hidden member?** Recommended: yes, party only; guild and friends do not. The sources do not say how the
original did it.
