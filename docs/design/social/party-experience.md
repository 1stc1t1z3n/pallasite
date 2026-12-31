# Experience of a kill shared by a party (BAL-05, party half)

Status: implemented in `PartyExperience` and `Entity.GiveKillExperience`. Not done here: the split by damage dealt between
attackers outside a party (the other half of BAL-05).

Source of the numbers: the official public wiki page on experience
(https://en-wiki.metin2.gameforge.com/index.php/EXP). The rules below are written in our own words.

## The rule

When a player kills a monster, the experience goes to the **sharing group**: the killer, plus every other member of the
killer's party who is

- online and **alive**,
- on the **same map** as the killer, and
- within **5000 units** of the monster (the same range the alignment share of a murder uses, `AlignmentRules.PartyRange`).
- **taking part** (S2-68, `docs/design/social/party-taking-part.md`): it hit a monster, was hit by one, healed or blessed a member, or took a harmful effect off one in the last `Game:Rates:PartyTakePartSeconds` (120; 0 turns the rule off). Who has not gets nothing, does not count for the bonus, and is told once. The killer always shares.

Proposed (S2-68, not built): a member also has to have taken part in the last minutes, see
[party-taking-part.md](party-taking-part.md).

A member who is offline, dead, on another map or farther than that gets nothing, and does not count for the bonus. The
killer always shares, also when the monster dies at long range. With no party the group is the killer alone.

For a monster with `E` base experience and level `M`, and a group of `N` members with levels `L1..LN`:

1. **Pool**: `E * (100 + bonus) / 100`. The bonus depends on how many members share the kill (below).
2. **Share**: the leader chooses how the pool is split, with the party settings the client already sends
   (`PartyParameterIn`, kept while the party lives and told to the members): **equal parts** (`1`, whatever the level) or
   **by level** (`0`, proportional to the levels). A new party shares by level, the
   mode the server already told the client when a player joined.
3. **Level difference**: the share is multiplied by the usual factor of that member's level against the monster's
   (`ExperienceConstants`, 0.01 to 1.8), exactly as a solo kill does for the killer.
4. **Server rate** (`Game:Rates:Exp`, BAL-01): the share is scaled by the rate of that member's own level, then added.

Alone (`N = 1`) there is no bonus and the steps give the solo kill, to the unit. The result is cut down at every step
(integer sums), so the total handed out never goes above `pool * 1.8` (the highest factor).

### The bonus

| Members sharing | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
|---|---|---|---|---|---|---|---|
| Bonus | 12 % | 18 % | 26 % | 40 % | 53 % | 70 % | 100 % |

The list is `Game:Rates:PartyBonus` (seven values, for 2 to 8 members; empty means this table), checked at start.
After **30 minutes** since the party was formed, **5 points more** are added to it until it disbands. The party keeps
the time it was formed (`PartyData.CreatedAt`).

## Table of cases

Monster `E = 1000`, level 50, rates at x1, equal parts unless it says otherwise.

| Group | Bonus | Pool | Shares (level factor in brackets) | Total |
|---|---|---|---|---|
| killer alone, level 50 | 0 | 1000 | 1000 (1.0) | 1000 |
| two at level 50 | 12 | 1120 | 560 + 560 | 1120 |
| three at level 50 | 18 | 1180 | 393 x 3 | 1179 |
| two at level 50, after 30 minutes | 17 | 1170 | 585 + 585 | 1170 |
| levels 40 and 60, equal parts | 12 | 1120 | 560 x 1.5 = 840; 560 x 0.50 = 280 | 1120 |
| levels 40 and 60, by level | 12 | 1120 | 448 x 1.5 = 672; 672 x 0.50 = 336 | 1008 |
| two at level 50, one far away or dead | 0 | 1000 | 1000 (the far one is not in the group) | 1000 |
| two at level 50, one offline | 0 | 1000 | 1000 | 1000 |
| eight at level 50 | 100 | 2000 | 250 x 8 | 2000 |
| rate x2.5 for level 1 to 69 | | | each share x2.5 after the level factor | |

## What we chose

- **Time bonus counted from the formation of the party.** The wiki says the party has to be together with at least two
  members online; we count the time since it was formed and only apply it when two or more share a kill. Counting only the
  minutes with two members online needs login and logout hooks on the party; it is not worth it for 5 points.
- **5000 units** is the range the project already uses for the alignment share.
- Both the table and the 5 points are the wiki's; the range and the way the time is counted are ours.

## Tests

`PartyExperienceTests` (the default and the configured bonus, equal and by-level splits, alone equals solo, the table above,
a seeded property that the total never exceeds the pool and every share equals the exact sum computed another way) and
`E2E/Party/PartyExperienceTests` (two bots in a party share a kill 8 and 8; a member far away gets nothing and the killer keeps
the whole kill).
