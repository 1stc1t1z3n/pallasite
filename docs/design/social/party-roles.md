# Party roles, the time together and the call (CG-19)

Status: implemented. Code: `PartyRoles`, `PartyManager.SetRole`, `PlayerEntity.PartyRole.cs`, `PlayerEntity.PartyCall.cs`,
`PartySetStateHandler`, `PartyUseSkillHandler`, `PartyLeaveHandler`. Tests: `PartyRolesTests`, `PartyRoleBonusTests`,
`E2E/Party/PartyRolesTests`, `E2E/Party/PartyCallTests`.

## Roles

The leader gives a member one of six roles (the client's numbers 2 to 7). The member has at most one, the leader none. Taking
one away first is the only way to change it. There is no cost and no wait beyond one change a second per leader. A role
can be given to a member who is far away or offline.

| Role | Number | Opens at Leadership | Places | Gives (`base + factor x k`) |
|---|---:|---:|---|---|
| Attacker | 2 | 10 | 1, 2 from 40 | attack, added to melee, bow and magic damage: `10 + 60k` |
| Blade fighter | 3 | 20 | 1 | maximum life: `50 + 1450k` |
| Blocker | 4 | 25 | 1 | seconds more on the **good** effects the member puts on himself or on others: `5 + 45k` |
| Skill master | 5 | 35 | 1 | maximum spirit: `25 + 600k` |
| Berserker | 6 | 20 | 1 | attack speed: `1 + 5k` |
| Defender | 7 | 40 | 1 | defence: `5 + 30k` |

**The blocker is different on purpose.** The classic rule adds the seconds to good and bad effects alike. Ours adds them to buffs only,
never to a stun, a slow, poison or fire, nor to the chance of fire: a stun a minute longer would end a fight. (`PartyRoleBonusTests`
checks that a stun and a slow keep their length.)

**The power table is the Leadership's own** (`PartyRoles.K`), made from the public numbers of the attacker role (15 at level 5, 20 at 10, 35 at
M1 = 20, 50 at G1 = 30, 72 at P = 40), one k for all six roles, in ten-thousandths:

| Leadership level | 0 | 5 | 10 | 20 | 30 | 40 |
|---|---:|---:|---:|---:|---:|---:|
| k | 0 | 0.0834 | 0.1667 | 0.4167 | 0.6667 | 1.0334 |
| Known from the public page | no | yes | yes | yes | yes | yes |

Level 0 is taken as 0 and every level between two points is on the straight line between them; above 40 it stays at 40. The public page also gives
the blade fighter's life at M1, G1 and P (610, 968, 1450); one k cannot fit both rows, so the attacker's is used and the life comes out a little higher
(654, 1016 and 1548). Numbers are whole, cut down. Life and spirit are added flat after the percent bonuses and outside their limits; defence is added like armour, not as a percent.

* The limits are checked on the server at each change: the role exists, the leader's Leadership opens it, a place of that role is free,
  and the party is not over the total the Leadership allows (1, 3, 4, 5 and 7 roles at 10, 20, 25, 35 and 40). Each refusal has its own text.
* Taking away frees the role the member really has, whichever role the packet names.
* A member who leaves or is removed loses the bonus and frees the place. If the leader's Leadership falls, the roles stay with the
  smaller number and only new ones are refused.

## When the bonus counts

The bonus counts while the member is near the leader: less than 5,000 units on the same map, or in the same dungeon at any
distance. It is looked at again every 3 seconds on the tick, a different start for each player, with no allocation (a player
with no party and no role costs one comparison). A role just given counts at once, even far away, until the next look. Too far:
the bonus goes at the next look and comes back by itself; the role stays. The leader's death changes nothing. When the leader logs out
all the bonuses go at once, the party and the roles stay, and they come back when he does.

This puts one small check in the tick of every player in a party; it is not a benchmarked path.

## Time together

Once, after `Game:Rates:PartyTimeBonusMinutes` (60) minutes, `Game:Rates:PartyTimeBonusPercent` (5) more experience, kept until the party ends and
added to the bonus of the number of members. It is a setting; 0 minutes turns it off.

## The call

From Leadership 20 (`Game:Party:CallFromLeadership`) the leader can call a member (party skill 2 of the window). Skill 1, the healing of the party, is not built, on purpose: no public page describes it.
Moving someone needs his yes, so there are guards of our own:

* the leader, with the Leadership; the target is a member in the game, on the same map and channel;
* neither is in a dungeon, an arena, a duel or a war, in a fight (`CallFightSeconds`), or dead;
* nothing open or pending on either side (a trade, a shop, the storage, the sash, a dialog, a reward: the shared list `WhyNot(Activity.Dungeon)`), asked when the call starts and again at the yes (the question itself is a dialog and is closed before the second look);
* a free place within `CallRadius` of the leader, found among 12 around him, with a free straight walk from the leader to it;
* a wait between calls (`CallWaitSeconds`), a longer one before the same member is asked again after a "no" or no answer (`CallRetrySeconds`), and a question to the member, with the same dialogue the dungeon entry uses: go, stay and do not be asked again (until he leaves the party), or stay (last: it is what closing the window answers); no answer in
  `CallAnswerSeconds` is a "no". The timer of a question is cancelled when the question ends, however it ends. When he says yes, everything is checked again, and he is put beside the leader on the same map (no reconnection).

No packet is new.

## Dungeons

Leaving, removing a member and ending the party (the leader leaving, or the second to last member) are refused, with a text, when the one who asks or the
member concerned is inside a dungeon; for an ending, when any member who is in the game is inside. A member who is offline has no place to look at.
