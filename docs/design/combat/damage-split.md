# Experience and drops split by the damage done (BAL-05, second half)

Status: implemented in `DamageTable` / `DamageSplit` (`src/Libraries/Game.Server/Party/DamageSplit.cs`) and `MonsterEntity`.
The party half is in `party-experience.md`; the two compose.

## The rule

Every monster keeps, while it lives, how much damage each **player** did to it, in lines. A line is a player together with the
party he was in **when he hit** (none, or the party's id): a party formed or joined in the last seconds does not change what was
done before, and a hit made inside a party is counted for the party. The damage counts in points really taken from its health
(a hit that overkills counts only what was left), as a `long`. The first 8 lines are in the monster; a monster with more
attackers (a stone, a boss) takes a bigger table of 64 more lines from the shared pool once, so a hit allocates nothing.
When even that is full, a new attacker takes the place of the smallest line (never the latest attacker's) if his hit is more than
what that line has accumulated, or at once if his hit is the one that kills (the killer always has a line); otherwise his
damage, like what was pushed out, goes to a **remainder** nobody can be rewarded for.

When the monster dies:

1. A line can be rewarded if its player is still here (see the table below). Lines of players still in the party they hit in are
   grouped, one attacker per party; the other lines are one attacker each. A group's damage is the sum of its lines.
2. The group with the **most damage** (a party counts as one, the damage of all its members added; the first to hit on a
   tie) first takes a fifth of the monster's experience, `E / 5` cut down. The rest, `E - E / 5`, is split between all the
   groups in proportion to their damage over **the damage of the lines that can be rewarded**: a group that did `d` of it gets
   `(E - E / 5) * d / R`, cut down, and the group with the most has the fifth on top. Alone, the fifth and the rest are the whole.
   The damage of whoever cannot be rewarded, and the remainder, is not in `R`: nobody's part shrinks because of them.
3. A group then shares its part as today (`party-experience.md`): the bonus of the members near, the leader's mode, each
   member's level factor, the rate, the cap of a tenth of the level. The line with the most damage in the group speaks for it;
   a group whose line is not in a party (or the player left it) shares with nobody.
4. The **drops**. The biggest damager is ONE character (the damage of his lines added, never a party's sum; alive, online, on the
   map, within 50 m; the killer always; the first on a tie). His level and bonuses make the drop tables, the quest items are his, and
   when only one item falls it is his. When **two or more items** fall they go in turn, from the last made to the first, to the
   characters who did at least a tenth of all the damage and are online, on the map and within 50 m (alive or dead), highest first, and
   begin again after the last; nobody with a tenth: nobody owns them. If the one whose turn it is has a party, the item goes to
   the next member in the party's own turn (one pointer in the party, kept from monster to monster, in the order of the members), who
   must be online, alive and within 30 m; nobody fits: he keeps it. Yang has no owner. While the ownership lasts, the owner picks the item up,
   or a member of the owner's own party does and the item goes to the owner: he must be able to receive a reward (online, alive, not leaving
   or warping), on the same map, within 50 m of the item, and have room; otherwise the picker is told the item is not his, or that the
   owner has no room, and it stays on the ground (still in his name until the ownership ends). A stranger, in a party or not, is refused.

Alone on a monster, the split is the whole experience and the owner the killer: nothing changes against before.

Can anybody gain from the damage of the others being left out? Only up to what the others lose, never past the whole: the shares
add up to at most `E` (checked by a property test), and removing a line that cannot be rewarded never lowers the part of a
group that does not hold it. Somebody who makes the others leave (kills them, in a duel or a fight where it is allowed) takes
their part, as he would have by hitting more; a second account that hits once and leaves gives all to the first, which is a
solo kill.

A monster that was led far from its birth place and then left alone (or whose leader was) comes back by itself: it is the leash of its
random steps (`Aggro:WanderRadius`) that walks it in, not a rule of the split. There is no separate walk home.

## A monster called by a metin

A monster a metin stone called (outside a dungeon's copy) gives the players half of its experience, cut down; the other half is added
to the stone's own experience, which the rules above share out when the stone breaks. A stone that goes away unbroken takes it along.
A stone with no experience of its own gets nothing, and then the monster gives the players all of it. The cap of one kill (a tenth of the
level) stays, on each receiver.

## Who is rewarded

| Case | What happens |
|---|---|
| Attacker offline (left the game) | Not rewarded; his damage is out of the total, the others split the whole |
| Attacker dead at the end | Not rewarded (as in a party) |
| Attacker on another map (warped away) | Not rewarded |
| Attacker farther than 5000 units from the monster at the end | Not rewarded (`PartyExperience.Range`, as the party rule) |
| The killer | Always rewarded, wherever he stands: he landed the last hit, and his line is never pushed out |
| Party member who did damage but is out (any of the above) | His line leaves the group and the total; the others of the party still share what is left of their part |
| Party member who did no damage, near | Takes part in the group's share as today (the group is one attacker) |
| Two parties and a solo player | Three attackers by their damage |
| Player joins a party during the fight | What he did before stays his own line; what he does after is the party's |
| Player leaves the party | His lines of that party stand alone, the damage is not lost |
| Poison or fire | Counted for the player who started it (the damage over time carries its owner), also after he left the party, and also while he is on another map: the kill is his, with all that follows (see below) |
| Skill, melee, ranged | All the same: a hit of the player |
| Mount | Not an attacker of its own: the rider's hits are the player's |
| Summoned helper or pet | None exists today; when one does, it must pass its owner as the attacker of its hits |
| Monster that heals | No monster heals today. Healing would not take damage off the table: the shares stay by what was dealt |
| Monster killed with no player damage (a GM kill, health set by a command) | No damage recorded: the killer takes it all, as before |
| Stone or boss with more than 8 attackers | Up to 72 lines; past that, the smallest give way as above and the rest is a remainder |
| Nobody can be rewarded | Nobody gets experience and the drops go to the last attacker, as before |

## Poison and fire after the giver moved or left

The damage over time is the only damage that can outlast its giver's presence. Fire is only ever damage over time, and no monster of ours gives one today; a player killed by the fire of a monster would lose no experience, items or alignment. Our choice, no public source.

- One road for all damage: a tick with nobody behind it passes every gate a tick with a living giver passes (safe zone, a boss held up by others, a vein, a campfire, the thresholds of a boss, the calls of a stone).
- **The giver is on another map or in a copy:** he is still the giver, and the ticks renew neither his fight clock nor anything of his protection. While he loads that map the ticks wait for him (at most 60 s). What was allowed when he gave it is not asked again while he is elsewhere: a mode, a party, a guild or a protection taken afterwards do not stop it. A gift that only a duel or a guild war allowed is not kept: it is judged at each tick, as any hit. A tick given to one he might not hit, such as a player protected below level 15, never hurts, also later.
- **The giver has left the game:** nobody is behind the ticks. A monster killed by one pays those who hurt it by the tally, as any kill (experience, quest, counters of a dungeon, drops); if nobody of the tally is there, the drops fall free. It may stand again as after any kill. A player killed by one loses no experience, items or alignment, and it is nobody's kill. Such a tick on a player asks only for a safe zone (no level, mode, party or guild).
- **On a ground with rules of its own** (a match or an arena, a kingdom war ground, the copy of a guild war, a wedding hall, the quiz) a poison or a fire hurts a player only while its giver is on that same ground; else it does nothing and goes out, without waiting for one who is loading a map.
- **Round two of the kingdom war:** a monster killed by a tick with nobody of its tally there scores for the kingdom of the player who left.

## Worked table

Monster `E = 1000`, level 50, players level 50, rates x1, no party bonus unless it says.

| Case | Damage | Experience |
|---|---|---|
| A alone | A 100 | A 1000 |
| A and B, not in a party | A 300, B 100 | A 800 (200 + 600), B 200 |
| A and B, equal | A 50, B 50 | A 600 (the first to hit has the fifth), B 400 |
| A and B in one party (12 %, equal parts) | A 300, B 100 | the group takes 1000, the pool is 1120, 560 each |
| A and a party of B and C | A 200, B 100, C 100 | a tie, A hit first: A 600, the group 400, with 12 % 448: 224 each |
| A and a party of B and C | A 200, B 150, C 150 | the party did 300, the most: 200 + 800 x 300 / 500 = 680, A 320; the party's 680 with 12 % is 761: 380 each |
| B offline | A 300, B 100 | A 1000 (B's damage is out of the total) |
| B on another map, C in a party with him and near | A 300, B 100, C 100 | A 800, C 200 (a party of one line) |
| killer B, A far away | A 300, B 100 (last hit) | B 1000 |
| overkill | A 100, last hit of 500 on 10 left | counts 10 |
| B and C join a party after hitting alone | A 100, B 60+10, C 60+10 | by the lines: A 100, B 60, C 60, the party 20: A is the owner |
