# The first hour

Author: `balance-designer`, 23 Dec 2026. State: **proposal**, for `feat/new-character-start` and the first three quests.
Computed by [first_hour.py](first_hour.py) on a server's own data; nobody played it. **Check on the model:** a naked level 1 against three dogs dies in 9.1 s in it; the trial gave ten.

**In short**
1. **With the kit, every class does the ten dogs without dying**, even with no potion if it rests between packs. No class is much worse off; the weakest are the sura and a shaman with a fan.
2. **The shaman's bell (5000) asks for level 10.** She starts with it worn, but if she takes it off she cannot put it back. Give her the fan (7000), her only weapon with no level.
3. **Half of the "wild dogs" do not count.** Every second pack is of 171, which looks the same and bites harder. The quest should count it too.
4. **Level 5 in about 10 minutes.** A limit of rewards for each account (QC-10) is hardly worth having now.

## 1. One, two and three dogs (101)

From full life, no point spent, no potion, one dog touched by each swing (the worst case). Each cell: seconds, life lost.

| Class | Level 1: one | two | **three** | Level 2: three | Level 3 | Level 4 | Level 5 |
|---|---|---|---|---|---|---|---|
| Warrior (760 life) | 4 s, 8 % | 8 s, 26 % | **13 s, 55 %** | 12 s, 47 % | 10 s, 37 % | 10 s, 33 % | 9 s, 24 % |
| Ninja (770) | 3 s, 8 % | 7 s, 24 % | **11 s, 48 %** | 9 s, 35 % | 8 s, 27 % | 7 s, 21 % | 6 s, 17 % |
| Sura (770) | 4 s, 10 % | 9 s, 31 % | **14 s, 64 %** | 12 s, 51 % | 12 s, 43 % | 10 s, 35 % | 10 s, 30 % |
| Shaman, bell (860) | 4 s, 7 % | 8 s, 24 % | **12 s, 48 %** | 11 s, 39 % | 10 s, 32 % | 9 s, 25 % | 9 s, 22 % |
| Shaman, fan (860) | 5 s, 9 % | 10 s, 30 % | **16 s, 61 %** | 14 s, 49 % | 13 s, 40 % | 11 s, 33 % | 10 s, 26 % |

- **In potions** (300 life each): three dogs at level 1 cost 1.2 (ninja) to 1.8 (shaman with a fan); at level 5, 0.5 to 0.9. Nobody dies to three from full life.
- If a swing touches two, three dogs take about 60 % of the time and of the life.
- Dogs always come in packs of three and all turn on whoever hits one: the columns "one" and "two" are the end of a fight, not a choice.
- **Three wolves (102) kill every class at level 1**, and nearly always at level 2. At level 3 the warrior, the ninja and a shaman with the bell win with 10 to 20 % of life left; the sura and a shaman with a fan usually die. Wolves do not attack first.

## 2. The ten dogs with five potions

| | Only packs of 101: potions used | Packs as the maps draw them, never resting: dead, potions | The same, resting to 80 % of life | Resting, no potion |
|---|---:|---:|---:|---:|
| Warrior | 1.9 | 7 %, 4.5 | 0 %, 4.3 | 0 % |
| Ninja | 0.2 | 0 %, 1.9 | 0 %, 0.8 | 0 % |
| Sura | 2.9 | **17 %**, 4.8 | 0 %, 4.9 | 0 % |
| Shaman, bell | 0.4 | 4 %, 2.8 | 0 %, 2.0 | 0 % |
| Shaman, fan | 2.5 | 8 %, 4.7 | 0 %, 4.7 | 0 % |

- **Yes, it can be done**, in 1 to 1.5 minutes of fighting on 101 alone and 2 to 3 with both kinds. What saves the newcomer is that life fills at each quarter of a level: one time in every two or three dogs at level 1.
- Resting means standing still: after 10 s without a hit, 15 life and 5 % every 3 s.
- **Five potions are right.** More would hide the lesson of the quest, to drink when life drops.

## 3. What to change

| Where | Now | Proposed | Why |
|---|---|---|---|
| `Game:NewCharacter`, the shaman's kit | 5000 | **7000**, worn | level 10 on the bell. She becomes like the sura, not worse. In the code's `ClassicKit`, so that no server has to know |
| `NewcomerQuest`, the kills that count | 101 | **101 and 171** | the same dog to the eye; today ten take about twenty |
| The Guard's text in `metin2_map_a1` | "the edge of the field" | say **which side**, or wait for the arrow (QM-07) | there the first packs, 62 m away, are mostly wolves, which kill a level 1; the good place is at 126 m. In the other two villages it is at 74 m |

Leave as they are: armour, no yang, no points, five potions. A helmet or a second armour at the start would take from the second quest what it teaches.

## 4. Minutes to level 5

| | Minutes |
|---|---:|
| Walking, 750 to 880 m in a straight line, half as much again for a newcomer | 4.4 |
| Seven talks and purchases of 20 s (a guess) | 2.3 |
| The dogs, both kinds, resting | 2.3 to 3.1 |
| Two or three more dogs after the rewards | 0.5 |
| **In all, every class** | **about 10** |

- Levels 1 to 4 ask 3,475 experience; the first two rewards are 2,800 of it (**81 %**). If 171 counts, ten dogs are fewer kills, and some ten more are needed: one or two minutes more.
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

## 7. Only a trial can tell

How many dogs a swing really touches, whether newcomers rest or run on, and whether they see the difference between the two dogs by the name alone.
