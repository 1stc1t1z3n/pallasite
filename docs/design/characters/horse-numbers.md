# The numbers of the horse

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Author: `balance-designer`, 23 Dec 2026. State: **proposal**, answers the six questions of `horse.md`, section 3. Nothing here is built or played.
Computed by [horse_numbers.py](../../../tools/analysis/horse_numbers.py) on a server's own data; no table of that data is here. The curves are ours, fitted to the pace of the classic game.
**The classic game is the measure; every place where this leaves it is marked (ours).**

**In short**
1. **Attack: keep the classic rule.** A level 30 horse doubles the attack *grade*, not the damage: with the skills one gives up, a rider does about 1.3 to 1.65 times the damage of the same character on foot.
2. **The speed matters more to the pace than the attack:** riding between packs is worth 18 to 29 % more experience an hour, fighting in the saddle 42 to 61 %. The approved hours to 99 did not count it (section 6).
3. **The three Monkey Dungeons are closed today,** so there is no medal, and piece 8 (the first horse) needs one. The first Monkey Dungeon has to open before it.

## 1. Life and stamina

| Horse level | Stamina: minutes of riding | Health: points |
|---|---|---|
| 1–10 | 24, and 4 more a level (60 at 10) | 3 + level: 4 at level 1, 33 at level 30 |
| 11–20 | 180, and 45 more a level (585 at 20) | |
| 21–30 | 720, and 50 more a level (1,170 at 30) | |

- **Stamina:** rest gives it back at half the pace it is spent, also while the owner is logged out. At 0 it throws the rider off. All classic in pace. Only the beginner horse makes one stop within a session.
- **Health (ours in the clock):** a point is lost for every **6 hours with the horse outside**, ridden or following. The classic game takes one every 3 days, logged out too; at 2 hours a day it is the same, and nobody comes back from a holiday to a dead horse. Level 1 lasts 24 hours outside, level 30 lasts 198.
- **One food gives back one point** and starts the 6 hours again. A new level or a revival fills both.
- **Bars:** health 0 dead, 1 up to 30 %, 2 up to 70 %, 3 above. Stamina 0 up to 10 %, then the same.

## 2. Attack and stats

**Stats of the horse:** the table of the public wiki ([Horse](https://en-wiki.metin2.gameforge.com/index.php/Horse), "Horse stats"), level by level, which is the classic game's own; it replaces the curve this page first proposed (STR 25 + level + 4 a kind, DEX four thirds of it). STR / DEX / VIT / INT: 26 / 35 / 18 / 9 at level 1, 35 / 46 / 23 / 12 at 10, 40 / 53 / 27 / 13 at 11, 48 / 64 / 32 / 16 at 20, 53 / 71 / 36 / 18 at 21 and 67 / 89 / 45 / 22 at 30 (the wiki's row for 30 belongs to a later version of the game; the 30 here is the classic one). Each counts only above the rider's own points; what he wears and eats is added after, and the maximum HP and SP are worked out from his own VIT and INT. The table is `HorseRules` (`Table`).

**Armour of the horse:** the body, head, feet and shield of the rider together count at least as much as the horse's armour: 32 at level 1, 37 at 10, 41 at 11, 46 at 20, 50 at 21 and 59 at 30 (no public source; the levels between are in a straight line). A named horse adds 20 on top. The worn bonuses and the party's defence come after.

**Attack:** as `AttackGrade` has it: the stat part is at least twice the STR, then 1/30 more a horse level (1/60 for a weapon sura), then the flat bonuses. **No change.**

Rider against the same character on foot, mean of six builds with +5 pieces and no bonuses. On foot he uses his skills; in the saddle his own attack blessing (cast before mounting) and the riding skills from 50:

| Character / horse | Attack grade | One hit | One monster | A pack of 5 | One player | Seconds to kill a player on foot |
|---|---:|---:|---:|---:|---:|---:|
| 35 / 11 | 1.64 | 1.67 | 1.38 | 1.19 | 1.42 | 9.7 → 7.7 |
| 50 / 20 | 1.88 | 1.92 | 1.39 | 1.19 | 1.44 | 10.5 → 8.1 |
| 50 / 21 | 1.96 | 2.02 | 1.37 | 1.28 | 1.46 | 10.5 → 7.7 |
| **50 / 30** | 2.37 | 2.47 | **1.65** | 1.53 | **1.86** | 10.5 → 6.0 |
| 65 / 30 | 2.19 | 1.93 | 1.33 | 1.34 | 1.40 | 9.5 → 6.9 |
| 75 / 30 | 2.10 | 1.96 | 1.32 | 1.37 | 1.38 | 10.0 → 7.4 |

By build, against one monster / one player:

| | 35 / 11 | 50 / 21 | 50 / 30 | 75 / 30 |
|---|---:|---:|---:|---:|
| Warrior, two-handed | 1.66 / 1.65 | 1.64 / 1.67 | 1.89 / 1.96 | 1.50 / 1.52 |
| Warrior, sword | 1.18 / 1.21 | 1.19 / 1.25 | 1.38 / 1.48 | 1.13 / 1.18 |
| Ninja, daggers | 1.71 / 2.26 | 1.64 / 2.10 | **2.05 / 2.88** | 1.32 / 1.51 |
| Sura, weapon | 1.46 / 1.49 | 1.41 / 1.45 | 1.58 / 1.68 | 1.37 / 1.44 |
| Sura, magic | 1.27 / 1.03 | 1.35 / 1.30 | 1.72 / 1.80 | 1.56 / 1.62 |
| Shaman | 0.97 / 0.85 | 1.02 / 0.98 | 1.29 / 1.32 | 1.05 / 1.03 |

- **Why the hit rises less for a warrior:** the weapon's damage is not multiplied. His hits still pay because the riding combo of a two-handed sword is almost twice as fast.
- **Why it rises more for ninja and mages:** they have little STR, and the horse lends its own. A shaman only gets back what her skills did.
- **50 / 30 is the peak and is rare:** level 30 takes a month at least. Who starts at 25 and plays 3 hours a day is at about 48 with a horse of 11, 54 with one of 21 and 57 with one of 30.
- **What the numbers do not show:** the rider gives up stuns, falls, healing and escapes, and both sides may ride.

**If a trial finds riders too strong,** the number to turn is the part of a level, not the stats:

| Part of a level | One monster, 50 / 21 | One player, 50 / 21 | One player, 50 / 30 | One player, 75 / 30 |
|---|---:|---:|---:|---:|
| **1/30 (classic, proposed)** | 1.37 | 1.46 | 1.86 | 1.38 |
| 1/60 | 1.16 | 1.15 | 1.38 | 1.12 |
| none, only the stats | 0.95 | 0.84 | 0.91 | 0.85 |

Make it a setting (`Game:Horse:AttackDivisor`, 30). At "none" nobody would fight from the saddle.

**For piece 5:**
- the horse's VIT raises the defence, **not the life**: take it in the point, not in `RecalculateMaxHpSp`;
- the speed check uses the riding motions and adds the classic's 50 points in the saddle, or it refuses honest hits;
- Power Wave (139) lands **one hit on each victim, twelve victims at most**: the skill table's 12 is the hits of the whole cast, and our server strikes once around the rider and refuses attack packets for it. The 139 in `HitsPerTarget` (10) is the original's ceiling against forged packets, and does nothing here;
- **left out (ours):** the classic gives 20 defence to a horse with a name. A name costs yang and should give looks only.

## 3. Medals and herbs

| Rank of the monkey | Pawn | Strong pawn | Knight | Strong knight | Boss of the dungeon |
|---|---:|---:|---:|---:|---:|
| Medal 50050 | 1/900 | 1/700 | 1/500 | 1/300 | always |
| Herb of that dungeon's horse | — | — | — | — | 1/2 |

| Dungeon of level | A medal in | An hour, casual / dedicated | Ten levels above it (dedicated) | Fifteen above |
|---|---:|---:|---:|---:|
| 22–29 (pink herb) | 560 kills | 1.1 / 1.7 | 0.9 | 0.2 |
| 35–41 (green herb) | 449 | 1.2 / 1.8 | 1.2 | 0.5 |
| 45–54 (blue herb) | 451 | 1.0 / 1.6 | 0.8 | 0.15 |

- **One hour in a dungeon is one medal**, and one test a day spends one. The 30 medals are 18 to 30 hours.
- Each boss comes back every 30 minutes: 48 medals a day for the whole realm in each dungeon, a reason to meet there.
- The level difference applies, as to every drop: past 65 the Monkey Dungeons give almost none. Medals can be traded, so who is late buys them, and the dungeons keep feeding low levels.

## 4. Prices

| What | Price | In hunting | |
|---|---:|---:|---|
| Beginner horse, 25 | 100,000 | 2.4 h | classic, right |
| War horse, 35 | 500,000 | 6.5 h at 35, 5.4 h at 40 | classic, right: ten tests take ten days, so nobody pays it the day he makes 35 |
| Military horse, 50 | 1,000,000 | 5.9 h | classic, right |
| Hay, carrot, red ginseng | 8,000 / 10,000 / 12,000 | 1 to 2 % of what is hunted while the horse is outside | the price in the data |
| Ticket, 10 minutes | 2,000 | 3 to 5 min at level 10 to 20 | ours |
| Sugar: a name for 30 days | 50,000 | 70 min at 25, 20 at 50 | ours; looks only |

All of it leaves the game: 1.6 M a character for the three horses, about a quarter of a set of eight pieces to +7.

## 5. Tests

Only monsters that stand on open maps today. "Alone": mean of the six builds with the horse of the level before, and 8 seconds to find each.

| Test | Monster (level) | Count | Alone | | Test | Monster (level) | Count | Alone |
|---:|---|---:|---:|---|---:|---|---:|---:|
| **War** | 2105 or 2107 (47, 51) | 100 | 25 min, on foot | | **Military** | 2158 (54) | **100** | 31 min, on foot |
| 12 | 654 (40) | 10 | 2 min | | 22 | 2107 (51) | 30 | 6 min |
| 13 | 655 (44) | 10 | 2 | | 23 | 657 (49) | 30 | 7 |
| 14 | 704 (44) | 15 | 4 | | 24 | 706 (49) | 30 | 8 |
| 15 | 2104 (44) | 20 | 5 | | 25 | 656 (46) | 40 | 9 |
| 16 | 656 (46) | 15 | 4 | | 26 | 2106 (48) | 50 | 10 |
| 17 | 2106 (48) | 20 | 5 | | 27 | 2158 (54) | 40 | 10 |
| 18 | 2105 (47) | 20 | 4 | | 28 | 757 (51) | 20 | 5 |
| 19 | 657 (49) | 20 | 6 | | 29 | 707 (51) | 20 | 5 |
| 20 | 706 (49) | 20 | 6 | | 30 | 2158 (54) | 60 | 15 |

- **Military (ours):** the classic's 300 of 1002 cannot be done: none stands on an open map. 100 of 2158 is the same life to bring down (0.56 against 0.53 million). Alone it does not fit in 30 minutes by a little, with one friend it does: that is what the party rule is for.
- **War:** 25 of 30 minutes alone at 35, against monsters of 47 and 51. Bring a friend, or wait for 40.
- **Supply:** of 757 and 707 about 11 stand and 227 come back in 30 minutes; every other has 680 or more. Several riders on 28 and 29 at once wait for each other; the rest do not.
- The first test (20 of 503) is fine: 120 stand.
- The table is data. When maps for 55 to 65 open, 26 to 30 should move there.

## 6. What the speed does to experience an hour

Of the 3 seconds that a kill costs besides the fight, 2 are taken as walking and 1 as picking up (a guess). Getting on and off takes 2 seconds a pack.

| Character / horse | On foot | Ride between packs, fight on foot | Fight in the saddle | the same, at 1/60 |
|---|---:|---:|---:|---:|
| 25 / 1 | 2.9 M | +29 % | cannot hit | |
| 35 / 11 | 5.1 M | +23 % | +49 % | +42 % |
| 45 / 11 | 3.7 M | +26 % | +45 % | +39 % |
| 50 / 20 | 3.1 M | +18 % | +42 % | +30 % |
| 55 / 21 | 2.9 M | +24 % | +53 % | +45 % |
| 60 / 30 | 1.8 M | +25 % | +61 % | +52 % |

- **At least half of the gain is the speed**, which no attack rule takes away. Halving the attack only moves the last column by 6 to 12 points.
- **The approved pace:** 1,299 hours to 99 were computed on foot. If the gains hold up to 99 (not computed: those maps are closed), it is some 1,050 hours with a horse to travel and some 870 fighting on it. The target was 1,200 to 1,300.
- **Recommended:** leave the horse as the classic has it, measure the hours of the first weeks, and correct with the experience rate if needed. Taking experience from who rides is not in the classic and would feel like a punishment. **The owner should know this before the horse opens**, because it changes a number he approved.
- Yang, drops and medals of an hour rise by the same share as the kills.

## 7. What only a trial can tell

1. How many monsters a hit from the saddle really touches (I took three, as on foot): it decides the pack column and section 6.
2. The bow: the server's data has no riding motion for it, so no number of the archer is here.
3. How long getting on, getting off and gathering a pack take in the client.
4. Whether two riders are a good duel, and whether one on foot has an answer to the speed.
