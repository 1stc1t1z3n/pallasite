# The first hour

Author: `balance-designer`, 23 Dec 2026. State: **proposal**, for `feat/new-character-start` and the first three quests.
Computed by [first_hour.py](../../../tools/analysis/first_hour.py) on a server's own data; nobody played it.
**Changed 24 Dec 2026: monsters hit at the classic's pace** (at least 2 s between two blows at attack speed 100, or the attack motion if longer; section 7), and 171 counts as 101. The first
version had them hit 1.4 to 1.8 times as often. It gave 9.1 s for a naked level 1 against three dogs, and the trial of that day ten: the model and the server agreed. With the new pace it is 16 s.

**In short**
1. **With the kit, every class does the ten dogs without dying**, with no potion and no rest. No class is much worse off; the weakest are the sura and a shaman with a fan.
2. **The shaman's bell (5000) asks for level 10.** She starts with it worn, but if she takes it off she cannot put it back. Give her the fan (7000), her only weapon with no level.
3. **Every second pack of "wild dogs" is of 171**, which looks the same and bites harder. The quest counts it since 23 Dec.
4. **Level 5 in about 10 minutes.** A limit of rewards for each account (QC-10) is hardly worth having now.

## 1. One, two and three dogs (101)

From full life, no point spent, no potion, one dog touched by each swing (the worst case). Each cell: seconds, life lost.

| Class | Level 1: one | two | **three** | Level 2: three | Level 3 | Level 4 | Level 5 |
|---|---|---|---|---|---|---|---|
| Warrior (760 life) | 4 s, 5 % | 8 s, 15 % | **13 s, 31 %** | 12 s, 26 % | 10 s, 20 % | 10 s, 18 % | 9 s, 13 % |
| Ninja (770) | 3 s, 4 % | 7 s, 13 % | **11 s, 26 %** | 9 s, 19 % | 8 s, 15 % | 7 s, 12 % | 6 s, 10 % |
| Sura (770) | 4 s, 5 % | 9 s, 17 % | **14 s, 36 %** | 12 s, 29 % | 12 s, 24 % | 10 s, 19 % | 10 s, 16 % |
| Shaman, bell (860) | 4 s, 4 % | 8 s, 13 % | **12 s, 27 %** | 11 s, 21 % | 10 s, 18 % | 9 s, 14 % | 9 s, 12 % |
| Shaman, fan (860) | 5 s, 5 % | 10 s, 16 % | **16 s, 34 %** | 14 s, 27 % | 13 s, 22 % | 11 s, 19 % | 10 s, 15 % |

- **In potions** (300 life each): three dogs at level 1 cost 0.7 (ninja) to 1.0 (shaman with a fan); at level 5, 0.3 to 0.5. Nobody dies to three from full life.
- If a swing touches two, three dogs take about 60 % of the time and of the life.
- Dogs always come in packs of three and all turn on whoever hits one: the columns "one" and "two" are the end of a fight, not a choice.
- **Three wolves (102) still kill at level 1:** always the ninja, the sura and a shaman with a fan; one warrior in four. From level 2 all win, with 10 to 30 % of life left (a shaman with a fan dies one
  time in seven). Wolves do not attack first.

## 2. The ten dogs with five potions

| | Fighting | Deaths, never resting and with no potion |
|---|---:|---:|
| Ninja | 62 s | 0 % |
| Shaman, bell | 69 s | 0 % |
| Warrior | 70 s | 0 % |
| Sura | 73 s | 0 % |
| Shaman, fan | 80 s | 0 % |

- **Yes, and without needing the potions.** Life never falls under half, where the model drinks: it fills at each quarter of a level, one time in every two or three dogs at level 1.
- **Keep the five potions.** They are for wolves and for who meets two packs at once. But the lesson "drink when life drops" no longer comes by itself with the dogs: the Guard's words have to carry it.

## 3. What to change

| Where | Now | Proposed | Why |
|---|---|---|---|
| `Game:NewCharacter`, the shaman's kit | 5000 | **7000**, worn | level 10 on the bell. She becomes like the sura, not worse. In the code's `ClassicKit`, so that no server has to know |
| `NewcomerQuest`, the kills that count | 101 | **101 and 171** (done) | the same dog to the eye |
| The Guard's text in `metin2_map_a1` | "the edge of the field" | say **which side**, or wait for the arrow (QM-07) | there the first packs, 62 m away, are mostly wolves, which kill a level 1; the good place is at 126 m. In the other two villages it is at 74 m |

Leave as they are: armour, no yang, no points, five potions. A helmet or a second armour at the start would take from the second quest what it teaches.

## 4. Minutes to level 5

| | Minutes |
|---|---:|
| Walking, 750 to 880 m in a straight line, half as much again for a newcomer | 4.4 |
| Seven talks and purchases of 20 s (a guess) | 2.3 |
| The ten dogs, both kinds | 1.0 to 1.3 |
| Eleven more dogs after the rewards | 2.0 to 2.2 |
| **In all, every class** | **about 10** |

- Levels 1 to 4 ask 3,475 experience; the first two rewards are 2,800 of it (**81 %**).
- **The third quest does not help to reach 5: it begins there.** Its 3,000 is exactly one level (5 to 6).

## 5. The rewards of the whole chain

The percentages in `quests/chain-01-the-village-bell.md` are now those of our curve; M4 and M7 were already right.

| Quest | Experience | Part of the level | Yang | The yang in hunting at that level |
|---|---:|---|---:|---:|
| M1, M2, M3 | 1,000, 1,800, 3,000 | 187 % of 2, 107 % of 4, 100 % of 5 | 5,500 | 10 min |
| M4 | 8,000 | 47 % of 8 | 5,000 | 9 min |
| M5 | 15,000 | 30 % of 11 | 8,000 | 14 min |
| M6 | 30,000 | 29 % of 14 | 12,000 | 25 min |
| M7 | 70,000 | 32 % of 17 | 25,000 | 1 h |
| Daily | 5 % of the level | | 2,000 and five potions | 4 min |

- **They make sense: keep them.** A level each while one learns, then a third of a level. From 10 on the experience is a thank-you (hunting gives it in a few minutes, and quest experience is not multiplied by the rate); what one feels is the yang and the piece.
- **Two items to change, both in M4:** the ninja of the Lâmina gets a sword worse than his own dagger (give 1001, dagger +1), and the one of the Arco gets a bow and no arrows (add 200 of 8000).
- Helmets of M2 and armours of M5 are of the right class, and can be worn at the level they are given.

## 6. A limit for each account (QC-10)

| What one character takes out | Yang | In about | An hour |
|---|---:|---:|---:|
| First two quests, and the kit, helmet and potions sold | 3,200 | 10 min | 19,000 |
| With the third quest (fifteen wolves; time estimated) | 6,200 | 16 min | 23,000 |
| **Hunting at level 10 / 50** | | | **35,000 / 170,000** |

- **Not worth having for these three quests.** Repeating them earns less than hunting at level 10, and it asks for a person at the keys. Who automates it uses many accounts, which a limit per account does not stop.
- **The later quests are where the yang is:** the whole chain gives 55,500, and 37,000 of it in the last two, at levels 12 to 20. That takes hours, so it is no farm either.
- **If it is wanted as a guard against making and deleting characters:** yang of each quest to the first **4 characters** of an account, for ever, counting deleted ones; experience, potions and helmet always. Four is what an account holds, so an honest player who fills it loses nothing, and one who starts again loses at most 55,500. Setting: `Game:Quests:YangCharactersPerAccount`, 4, with 0 for no limit.
- **Priority: from P1 to after the chain is whole.** The movement log already counts the yang by reason; look there first.

## 7. The pace of the monsters, and the first thirty levels

**The wait between two blows** is the longer of two times: 2 s scaled by the attack speed (at 100 or more, 200 / speed; under 100, 2 s × (200 − speed) / 100), and the attack motion, which the speed does not
shorten. So 2 s at 100, 2.8 s at 60, 1.33 s at 150.

Hunting alone, no quests, mean of the four classes, +3 pieces from level 10, the best of three open maps at each level, the loss of experience at death counted. The simulation is not in this repository:

| | Before | Magic blows only | Magic blows and the new pace |
|---|---:|---:|---:|
| Hours to level 10 | 0.7 | 0.7 | 0.7 |
| Hours to level 20 | 3.5 | 3.5 | 3.4 |
| Hours to level 30 | 13.2 | 13.5 | **12.3** |
| Hours to level 40 | 37.8 | 39.2 | 36.4 |
| Deaths on the way to 30 | 3 | 12 | 2 |

- **The magic blows need the pace.** Alone they make a wall from 20 to 25 for the sura and the shaman; together there is none.
- The first ten levels are the same, and the pace from 10 to 40 moves by less than 10 %: no rate has to change.

## 8. Only a trial can tell

How many dogs a swing really touches, whether newcomers rest or run on, and whether they see the difference between the two dogs by the name alone.
