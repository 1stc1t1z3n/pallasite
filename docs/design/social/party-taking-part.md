# Who shares the experience of a party: taking part (S2-68)

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Status: proposed, waiting for the owner. It adds one condition to [party-experience.md](party-experience.md); everything else
there and in [damage-split.md](../combat/damage-split.md) stays.

## The problem

Today a member shares when he is alive, on the same map and within 5000 units of the monster. An account left standing beside the
hunter gets a full share and raises the bonus of the party, for doing nothing.

Monster of 1000 experience, everybody at its level, equal parts:

| Party | Today | With the rule |
|---|---|---|
| one hunts, one parked | 560 + 560 | 1000 + 0 |
| one hunts, seven parked | 250 to each, 2000 in all | 1000 to the hunter |
| three hunt, five parked | 250 to each | 393 to each of the three |
| three hunt, a healer who blesses them | 315 to each | the same |

The original has no such rule in the public sources: the [English](https://en-wiki.metin2.gameforge.com/index.php/Group) and
[German](https://de-wiki.metin2.gameforge.com/index.php/Gruppe) wikis speak of distance, number and level, never of what a member
does. The rule is therefore **ours**, as small as possible, and a setting turns it off.

## The rule

**A member shares a kill when he is alive, near, and has taken part in the last 2 minutes.**

Taking part is any one of these:

| Act | Counts until |
|---|---|
| doing damage to a monster or metin, of any size | 2 minutes later |
| being hit by a monster, also when the hit is dodged or blocked | 2 minutes later |
| healing a member of the party who had life to recover | 2 minutes later |
| putting a blessing on another member of the party, or renewing it | the end of the blessing, at least 2 and at most 5 minutes later |
| taking a harmful effect off another member | 2 minutes later |

Not taking part: walking, talking, picking up, potions, a blessing on oneself, sitting beside the leader, being the leader,
fighting players.

1. **It is not asked of this monster but of the last minutes.** Whoever pulls the next group, looks at the bag or answers a
   message goes on sharing. A healer needs no hit, ever.
2. The acts have to be on the map of the kill. They are forgotten on changing map and on leaving the game, not on dying: who
   gets up goes on where he was.
3. **Whoever does not take part is left out entirely:** no share, and not counted for the bonus. The others get exactly what they
   would get without him.
4. The line that speaks for the group did damage to this monster, so there is always somebody to share.
5. Entering a party gives nothing by itself. The first hit or blessing does.
6. **He is told, once:** at the first kill that leaves him out, and again only after having taken part in between.
7. It is about the experience. Drops, the alignment, the 30 minutes of the party and who may be a member do not change. Quests
   that count kills for the group use the same list when they are built (QM-04).

| Text | Portuguese | English |
|---|---|---|
| `party.not-taking-part` | Não participas há {0} minutos: não recebes experiência do grupo. Luta, cura ou abençoa para voltares a receber. | You have not taken part for {0} minutes: you get no experience from the party. Fight, heal or bless to receive it again. |

## Why so

- **Why not "damage to this monster":** it punishes the healer, the one who holds five monsters while the others kill the sixth,
  and the slow one in a group with area skills.
- **Why not a share in proportion to the damage:** it turns a party into a race and takes away the reason to be one.
- **Why the blessing counts for its time:** a healer who has just blessed everybody has done the work of the next minutes. The limit
  of 5 keeps one long blessing from paying for an evening.
- **Why 2 minutes:** longer than a pause, a walk between two groups or a full load of potions; short enough that an account left alone
  is out before the second group of monsters.

**What it does not stop:** a program that presses a key every two minutes. It is then a bot, and it is looked for as one. An account
that really blesses is not parked, even when it is the second window of the same person.

## For the engineers

- One value per player: *takes part until*, a time of the monotonic clock, only written in the tick and never saved. Each act sets
  it to the later of the two times.
- `NearPartyMembers` asks it for everybody but the killer. No list, no allocation, one comparison per member (rule 5).
- Damage is noted where the damage table of the monster gets its line; the poison of somebody counts for him, as there.
- Settings in `Game:Rates`: `PartyTakePartSeconds` (120; 0 turns the rule off, as the original), `PartyBlessingMaxSeconds` (300).
- `party-experience.md` gets the condition and its table when this is built.
- One PR, with the bots below.

## Cases for tests

Monster of 1000 at the level of everybody, rates x1, equal parts, fake clock. H hunts, X is the one in question.

| # | X does | H | X |
|---|---|---|---|
| 1 | nothing since he entered the party | 1000 | 0, and one text |
| 2 | nothing, at the next ten kills | 1000 each | 0, no other text |
| 3 | hit another monster 119 s ago | 560 | 560 |
| 4 | the same, 121 s ago | 1000 | 0 |
| 5 | one hit of 1 damage on this monster | 560 | 560 |
| 6 | was hit by a monster 60 s ago and did not hit back | 560 | 560 |
| 7 | dodged that hit | 560 | 560 |
| 8 | healed H, who was hurt | 560 | 560 |
| 9 | healed H, who had full life | 1000 | 0 |
| 10 | blessed H for 240 s, 200 s ago | 560 | 560 |
| 11 | blessed H for 1800 s, 299 s ago, then 301 s ago | 560, then 1000 | 560, then 0 |
| 12 | blessed only himself | 1000 | 0 |
| 13 | blessed somebody outside the party | 1000 | 0 |
| 14 | walks, talks and picks up things | 1000 | 0 |
| 15 | hit a player in a duel | 1000 | 0 |
| 16 | hit a monster, then died and got up 30 s later | 560 | 560 |
| 17 | hit a monster, then is dead at the kill | 1000 | 0, as today |
| 18 | hit a monster, then warped here from another map | 1000 | 0 until his first act |
| 19 | hit a monster and is 5001 units away | 1000 | 0, as today |
| 20 | takes part again after having been left out | 560 | 560; left out later, he is told again |
| 21 | his poison is still hurting a monster | 560 | 560 |
| 22 | is the leader and does nothing | 1000 | 0 |

| # | Other cases | Expected |
|---|---|---|
| 23 | H, two who hit and five parked | 393 to each of the three, 0 to the five |
| 24 | party for more than 30 minutes, H and one parked | 1000: the 5 points need two who share |
| 25 | two parties on one monster, one with parked members | the parts of the two parties do not change; only the inside of the first |
| 26 | by level, 40 and 60, the 60 parked | the 40 gets the solo kill, with his own level factor |
| 27 | `PartyTakePartSeconds` 0 | all of `PartyExperienceTests` as today |
| 28 | property: random parties and acts | the sum never above the pool; leaving out a parked member never changes the others against a party without him |
| 29 | benchmark: a kill with 8 members | no allocation, no regression above 5 % |
| 30 | E2E: two bots, one stands for 121 s | the hunter gets the whole kill, the other the text; one hit later they share |

## Decision for the owner

**Is the rule on from the start, with 2 minutes?** Recommended: yes. It is the only part of the party that departs from what is known
of the original, and it only touches those who do nothing. With 0 it is the original.
