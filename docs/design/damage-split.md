# Experience and drops split by the damage done (BAL-05, second half)

Status: implemented in `DamageTable` / `DamageSplit` (`src/Libraries/Game.Server/DamageSplit.cs`) and `MonsterEntity`.
The party half is in `party-experience.md`; the two compose.

## The rule

Every monster keeps, while it lives, how much damage each **player** did to it (a table of 8 attackers inside the monster, no
allocation per hit). The damage counts in points really taken from its health: a hit that overkills counts only what was left.
When the monster dies:

1. The attackers that can still be rewarded are **grouped**: the members of one party (as it is at the moment of death) are
   one attacker, a player outside a party is one alone. A group's damage is the sum of its members'.
2. The monster's experience is split between the groups in proportion to their damage: a group that did a fraction `d / T`
   of all the damage (`T` is the total dealt, including what nobody can be rewarded for) gets `E * d / T`, cut down.
3. A group then shares its part **as today** (`party-experience.md`): the bonus of the members near, the leader's mode, each
   member's level factor, the rate, the cap of a tenth of the level. The member of the group who did the most damage is the
   one the share is worked out around.
4. The **drops** belong to the member who did the most damage in the group that did the most. Ties go to whoever hit first.
   The same player is the one the drop tables read (level difference, luck) and the name the ground items carry.

Alone on a monster, the split is the whole experience and the owner the killer: nothing changes against before.

## Who is rewarded

| Case | What happens |
|---|---|
| Attacker offline (left the game) | Not rewarded; his part is lost, not given to the others |
| Attacker dead at the end | Not rewarded (as in a party) |
| Attacker on another map (warped away) | Not rewarded |
| Attacker farther than 5000 units from the monster at the end | Not rewarded (`PartyExperience.Range`, as the party rule) |
| The killer | Always rewarded, wherever he stands: he landed the last hit |
| Party member who did damage but is out (any of the above) | His damage leaves the group's too; the others of the party still share what is left of their part |
| Party member who did no damage, near | Takes part in the group's share as today (the group is one attacker) |
| Two parties and a solo player | Three attackers by their damage |
| Player joins or leaves a party during the fight | The party is the one at the moment of death; damage stays with the player |
| Poison or fire | Counted for the player who started it (the damage over time carries its owner), also after he left the party |
| Skill, melee, ranged | All the same: a hit of the player |
| Mount | Not an attacker of its own: the rider's hits are the player's |
| Summoned helper or pet | None exists today; when one does, it must pass its owner as the attacker of its hits |
| Monster that heals | No monster heals today. Healing would not take damage off the table: the shares stay by what was dealt |
| Monster killed with no player damage (a GM kill, health set by a command) | No damage recorded: the killer takes it all, as before |
| More than 8 attackers at once | The one that did the least gives way to a newcomer that does more; the rest stays in the total, so the shares only shrink, never grow |
| Total damage 0 | Nothing split (the case above) |

The shares never add up to more than the monster's experience: each group's part is `E * d / T` cut down with `d <= T`, and
the groups' `d` add up to at most `T`. The level factor (up to 1.8) and the party bonus act after it, as in a solo kill.

## Worked table

Monster `E = 1000`, level 50, players level 50, rates x1, no party bonus unless it says.

| Case | Damage | Experience |
|---|---|---|
| A alone | A 100 | A 1000 |
| A and B, not in a party | A 300, B 100 | A 750, B 250 |
| A and B, equal | A 50, B 50 | 500 each |
| A and B in one party (12 %, equal parts) | A 300, B 100 | the group takes 1000, the pool is 1120, 560 each |
| A and a party of B and C | A 200, B 100, C 100 | A 500, the group's 500 with 12 %: 560, 280 each |
| B offline | A 300, B 100 | A 750 (B's 250 is lost) |
| B on another map | A 300, B 100 | A 750 |
| killer B, A far away | A 300, B 100 (last hit) | B 250 |
| overkill | A 100, last hit of 500 on 10 left | counts 10 |
