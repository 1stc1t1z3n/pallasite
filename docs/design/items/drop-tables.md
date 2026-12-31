# Drop tables (BAL-09)

Author: `balance-designer`, 22 Dec 2026; who drops books, stones, scrolls and materials checked against the public wikis on 27 Dec 2026 (section 2.3). State: **design, levels 1 to 99** (monsters of level 1 to 110).

Today almost nothing can be found: by the server's data, 86 of 5,811 items have a source. This document says what falls, from
whom and how often. **The tables here are the source**: `drop_tables.py` reads the ones marked `table:` and writes the server's
files from them. To change a chance, change it here and run the script; the written file is never edited.

```shell
python -I tools/analysis/drop_tables.py --data <server>/data --out <server>/data
```

It reads the data folder as the game server does, and nothing else: no other copy of the data is needed. It writes:

| File | What | When |
|---|---|---|
| `mob_drop_item.txt` | What falls (section 2) | always |
| `shops.tsv`, `shop_items.tsv` | The three village shops (section 2.2); the shops of other keepers stay | always |
| `mob_proto` | The same monster table with yang where it had 0 (section 2.1) | only with `--yang`; the data's own stays as `mob_proto.before-yang` |

**All or nothing.** Every old file is read and understood before the first one is written: a line that is not of its table stops the script, with the file and
the line, and nothing changes. The new files are written beside and then take the place of the old ones. The first time, each old file is copied: the
drops and the shops to `.before-drop-tables`, the monster table to `.before-yang`. A later run takes the data's own yang from that copy, so a change
in section 2.1 is applied; if the operator puts in another monster table, the script sees that the copy is of the old one and makes a new one.

The numbers are ours. The items and monsters are not listed here: the script finds them in the operator's own data by what they are
(kind, level, class, creature), so no table of the original enters the repository. The written file stays in the data folder, which git ignores.

**What was in the file stays.** In `mob_drop_item.txt` the script only writes the groups of the monsters it covers, and their names begin with
`drop_tables_`:

- the `Kill` and `Drop` groups that others wrote for those same monsters are replaced;
- everything else stays byte for byte: the groups of other monsters, all the `Limit` groups and the comments;
- a second run knows its own groups by the name and writes them again, so running it twice gives the same file;
- before the first write, the old file is copied to `mob_drop_item.txt.before-drop-tables`;
- at the end it says how many groups it kept, replaced and wrote again.

## 1. The rules, in words

1. **A monster gives pieces of its own level, never above it.** For each kind of piece it gives the best ordinary family that is not
   above its level. So whoever hunts at their level finds what they can wear.
2. **Every creature has its own.** The kinds of equipment are dealt to the common creatures of each ten levels.
   A creature gives everything, but its favourite kinds four times more often, and those also in the family before. It is what made
   players say "for that, go to the tigers".
3. **Stronger monsters give more**: strong pawns, knights and strong knights, then metins and bosses.
4. **Pieces fall low**, from +0 to +2 from monsters, up to +4 from metins and +5 from bosses. Going up is the blacksmith's work.
5. **Upgrade materials fall from the monster that owns them**, by the server's data or by the pages of the wiki (section 2.3): the bear's from
   bears. The ones that no monster on the maps owns, such as the pearls, come from metins and bosses.
6. **The special weapons** (of level 30, 38, 52, 70 and 80) are a prize. They never fall from an ordinary monster; the ones above 30, only
   from bosses and the great metins.
7. **The last equipment is slow.** From monsters of level 87 up, pieces are three times rarer than just below. Nothing above level 99 falls.
8. **Books, spirit stones and soul stones are the reason to break metins.** An ordinary monster never gives one, as in the classic game.
9. **The level difference applies to everything**, with the table the server already has: hunting far below one's level gives little.

## 2. The numbers

**Pieces per kill**, with the player at the monster's level. `1/100` is one in a hundred kills; `1.5` is one always and another half
of the times; "Count" is how many come together.

<!-- table: chances -->
| Item | Monsters of level | Count | Pawn | Strong pawn | Knight | Strong knight | Metin | Boss |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| equipment | 1–45 | 1 | 1/100 | 1/80 | 1/60 | 1/15 | 1.5 | 3 |
| equipment | 46–59 | 1 | 1/500 | 1/400 | 1/300 | 1/200 | 1.5 | 3 |
| equipment | 60–74 | 1 | 1/600 | 1/480 | 1/360 | 1/240 | 1.5 | 3 |
| equipment | 75–86 | 1 | 1/800 | 1/650 | 1/500 | 1/350 | 1.5 | 3 |
| equipment | 87–110 | 1 | 1/2,500 | 1/2,000 | 1/1,600 | 1/1,000 | 1 | 3 |
| own material | 1–45 | 1 | 1/190 | 1/150 | 1/110 | 1/40 | — | 2 |
| own material | 46–110 | 1 | 1/190 | 1/160 | 1/140 | 1/120 | — | 2 |
| material without a monster | 25–45 | 1 | — | — | — | — | 1/3 | 1 |
| material without a monster | 46–110 | 1 | — | — | — | — | 1/2 | 2 |
| red potion | 1–110 | 2 | 1/40 | 1/40 | 1/30 | 1/30 | 1 | 1 |
| blue potion | 1–110 | 2 | 1/80 | 1/80 | 1/60 | 1/60 | 1 | 1 |
| skill book | 5–59 | 1 | — | — | — | — | 1/2 | — |
| skill book | 60–74 | 1 | — | — | — | — | 2/3 | — |
| skill book | 90–110 | 1 | — | — | — | — | 2/3 | — |
| blessing scroll | 50–84 | 1 | 1/800 | 1/750 | 1/700 | 1/650 | — | 1/15 |
| blessing scroll | 85–110 | 1 | 1/850 | 1/800 | 1/750 | 1/700 | 1/50 | 1/15 |
| green change | 10–45 | 1 | — | — | — | 1/80 | 1/5 | 1/2 |
| green add | 10–45 | 1 | — | — | — | 1/120 | 1/8 | 1/3 |
| change | 46–110 | 1 | — | — | — | 1/1,500 | 1/5 | 1/2 |
| add | 46–110 | 1 | — | — | — | 1/2,500 | 1/8 | 1/3 |
| spirit stone | 90–110 | 1 | — | — | — | — | 60 % | — |
| soul stone | 40–110 | 1 | — | — | — | — | 1/32 | 1/20 |
| first grade sash | 50–110 | 1 | — | — | — | — | 1/25 | 1/3 |
| special weapon of level 30 | 30–45 | 1 | — | — | — | 1/2,000 | 1/200 | 1/40 |
| special weapon of level 30 | 46–59 | 1 | — | — | — | — | 1/200 | 1/40 |
| special weapon of level 38 | 42–59 | 1 | — | — | — | — | — | 1/60 |
| special weapon of level 52 | 52–79 | 1 | — | — | — | — | — | 1/60 |
| special weapon of level 70 | 70–110 | 1 | — | — | — | — | 1/300 | 1/60 |
| special weapon of level 80 | 80–110 | 1 | — | — | — | — | 1/300 | 1/60 |

- **Equipment** is one draw: the kind first, then the upgrade level.
- **A skill book** is of any of the eight branches. Only the books of the first five or six skills of each branch, not the later ones.
- **Potions** follow the level of the monster: small, medium, large.
- **Green change and green add** are the items that change and add bonuses on pieces up to level 40. They are the only two the script has by
  number (71151 and 71152), because the server's own code knows them by number too.
- **Spirit stones:** metins of level 25 to 70 give one 60 % of the times by the server's configuration, and that stays. These tables add the
  metins from 90 up. The ones of 75, 80 and 85 give none, and no skill book either (section 2.3).
- **Change and add** are the same two items for pieces above level 40.
- **A first grade sash** is where the sash system begins: without it there is nothing to combine.
- **Boss boxes:** the server opens boxes now (`item-boxes.md`). Until the data has the groups, the boss drops its prizes on the ground, the same ones the box
  would have.

**Upgrade level of a piece:**

<!-- table: upgrade level -->
| Source | +0 | +1 | +2 | +3 | +4 | +5 |
|---|---:|---:|---:|---:|---:|---:|
| Monster | 70 % | 22 % | 8 % | — | — | — |
| Metin | 35 % | 30 % | 20 % | 10 % | 5 % | — |
| Boss | — | 20 % | 35 % | 25 % | 15 % | 5 % |

**Which potion:**

<!-- table: spirit stones -->
| +2 | +3 | +4 |
|---:|---:|---:|
| 50 % | 44 % | 6 % |

<!-- table: potions -->
| Monsters of level | Step |
|---|---:|
| 1–19 | 1 |
| 20–39 | 2 |
| 40–110 | 3 |

**How the kinds are dealt:**

<!-- table: dealing -->
| What | Value |
|---|---:|
| creatures that favour each kind of equipment | 2 |
| times a favourite kind is likelier | 4 |
| older family, share of a favourite kind | 0.3 |

**The materials of a map.** The server's data names one material for a monster, and leaves out the ones below. The pages of the public wiki say whose
they are. The script finds the material by the equipment that asks for it first, and gives it to the monsters of these levels on that map, without
the bosses. A monster with more than one gives each less often, so an hour gives the same number.

<!-- table: materials by map -->
| Map | Monsters of level | First asked for by equipment of level | To reach | Who and what, by the wiki |
|---|---|---:|---:|---|
| `metin2_map_n_desert_01` | 47 | 25 | +8 | Scorpion Archer: Scorpion Tail+ |
| `metin2_map_n_desert_01` | 51 | 46 | +5 | Snake Archer: Snake Tail+ |
| `metin2_map_trent` | 67–70 | 65 | +5 | Ghost Stump, Dryad, Ghost Willow: Plant Sap |
| `metin2_map_nusluck01`, `metin2_map_WL_01` | 68, 70, 75 | 65 | +6 | Ogre Warrior, Butcher and Berserk: Orc Club |
| `metin2_map_WL_01` | 69, 72, 76 | 80 | +6 | Stone Golem, Stone Cruncher, Giant Rock Golem: Quartz Sand |
| `metin2_map_trent02` | 74–80 | 80 | +7 | Red Ghost Tree, Stump, Dryad and Willow: Magic Seeds |
| `metin2_map_trent02` | 82 | 21 | +8 | Red Evil Tree: Clam |
| `metin2_map_skipia_dungeon_01` | 81, 82, 84–89 | 21 | +8 | The underworld ice creatures and the Setaou: Clam |
| `metin2_map_skipia_dungeon_01` | 85 | 80 | +8 | Underworld Ice Golem: Water Crystal |
| `metin2_map_skipia_dungeon_02` | 91–95 | 21 | +8 | Setaou Soldier, Archer and Magistrate: Clam |
| `metin2_map_skipia_dungeon_02` | 91–97 | 80 | +4 | Setaou from Soldier to Commander: Demon's Ashes |
| `metin2_map_skipia_dungeon_02` | 95–97 | 80 | +9 | Setaou Magistrate and Commander: Blue Crystal |
| `metin2_map_skipia_dungeon_01`, `metin2_map_skipia_dungeon_02` | 87–95 | 87 | +1 | The Setaou but the Commander: Fencing Pamphlet |

**The hourly targets** (section 5.2 of `game-loop-and-balance.md`), and the hour they are counted in: a dedicated player, at the level of the monsters.

<!-- table: an hour -->
| Levels | Kills | Metins | Bosses | Pawn | Strong pawn | Knight | Strong knight |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1–49 | 850 | 4 | 0.5 | 60 % | 30 % | 7 % | 3 % |
| 50–110 | 700 | 4 | 0.5 | 20 % | 40 % | 25 % | 15 % |

<!-- table: hourly targets -->
| Item | Levels | Per hour |
|---|---|---:|
| skill book | 5–59 | 2 |
| skill book | 60–74 | 2.67 |
| skill book | 75–89 | 0 |
| skill book | 90–110 | 2.67 |
| soul stone | 1–39 | 0 |
| soul stone | 40–110 | 0.15 |
| blessing scroll | 1–49 | 0 |
| blessing scroll | 50–110 | 1 |
| own material | 1–110 | 4–6 |
| spirit stone | 75–89 | 0 |
| spirit stone | 90–110 | 2.4 |

**What the check demands:**

<!-- table: set targets -->
| Set of level | Half have it by level |
|---:|---:|
| 10 | 26 |
| 20 | 28 |
| 30 | 32 |
| 40 | 42 |
| 50 | 54 |
| 75 | 80 |
| 90 | 96 |

A full set is eight pieces the class can use: weapon, armor, helmet, shield, bracelet, shoes, necklace and earrings, each of the best
family of that level or better.

### 2.1 Yang of the monsters

The monster table that comes with the client has 0 yang in every monster, and a server that uses it has no yang from hunting. The script says so at once.
With `--yang` it writes this table of ours, only in the monsters that have 0. It is the average of a pile, times the rank; each pile is between 80 % and
120 % of that. How often a kill gives yang stays the server's rule, and `Game:Rates:GoldDrop` and `GoldAmount` apply as always.

<!-- table: yang -->
| Monster of level | Yang |
|---:|---:|
| 1 | 20 |
| 10 | 45 |
| 20 | 110 |
| 30 | 150 |
| 40 | 190 |
| 50 | 200 |
| 60 | 415 |
| 70 | 600 |
| 80 | 800 |
| 90 | 970 |
| 110 | 1,300 |

<!-- table: yang by rank -->
| Pawn | Strong pawn | Knight | Strong knight | Metin | Boss |
|---:|---:|---:|---:|---:|---:|
| 1 | 1.4 | 1.7 | 1.7 | 4 | 20 |

By ten levels it stays within 12 % of the yang per hour of the study (`game-loop-and-balance.md`, section 3.1), and a player makes 229 M from 1 to 99
against 223 M there.

### 2.2 Village shops

Potions, arrows and first pieces at +0. The price is the item's own, which the server takes from its data. The first weapon of most classes costs nothing
there, and sells for nothing.

<!-- table: shops -->
| Keeper | Item | Of level | Count |
|---:|---|---|---|
| 9001 | weapon | 0, 10, 20 | 1 |
| 9001 | arrow | 0–50 | 200 |
| 9002 | armor | 0–20 | 1 |
| 9002 | helmet | 0–20 | 1 |
| 9002 | shield | 0–20 | 1 |
| 9002 | shoes | 0–20 | 1 |
| 9003 | red potion | 1–3 | 1, 50 |
| 9003 | blue potion | 1–3 | 1, 50 |
| 9003 | bracelet | 0–20 | 1 |
| 9003 | necklace | 0–20 | 1 |
| 9003 | earrings | 0–20 | 1 |

The weapon shop has only levels 0, 10 and 20 because its window has 40 places. Arrows go up to level 50: no drop can feed an archer.

### 2.3 Who drops it, and from which page

The wikis are the public ones of the game, `en-wiki`, `de-wiki` and `pt-wiki` at metin2.gameforge.com. **They say who, never how often: every chance in
this document is our choice, with no public source**, made to meet the hourly targets. Where a page of today differs from its version of 2010, the older one is the classic game.

| What | Who, by the pages | Pages |
|---|---|---|
| Skill book | Every metin from level 5 that is not in a dungeon, but not the ones of 75, 80 and 85. No ordinary monster of these levels, and of the bosses only the Demon King, who is on no map | en: [Skill Book](https://en-wiki.metin2.gameforge.com/index.php/Skill_Book) (the same in April 2010), [Metin:List](https://en-wiki.metin2.gameforge.com/index.php/Metin:List); de: [Fertigkeitsbuch](https://de-wiki.metin2.gameforge.com/index.php/Fertigkeitsbuch) |
| Soul stone, which a grand master reads | Every metin from level 40; every boss and every monster of stage 5 above level 40. No ordinary monster | en: [Soul Stone](https://en-wiki.metin2.gameforge.com/index.php/Soul_Stone); de: [Seelenstein](https://de-wiki.metin2.gameforge.com/index.php/Seelenstein); pt: [Pedra da Alma](https://pt-wiki.metin2.gameforge.com/index.php/Pedra_da_Alma) |
| Spirit stone | Every metin from level 25 that is not in a dungeon, but not the ones of 75, 80 and 85 | en: [Spirit Stones](https://en-wiki.metin2.gameforge.com/index.php/Spirit_Stones); [Metin Pung-Ma](https://en-wiki.metin2.gameforge.com/index.php/Metin_Pung-Ma) and [Metin Tu-Young](https://en-wiki.metin2.gameforge.com/index.php/Metin_Tu-Young) as they were in April 2010 |
| Blessing scroll | Any monster of stage 1 to 4, for a player of level 50 or more; metins from level 85; the boxes of the bosses from Chief Orc (level 50) up | en: [Blessing Scroll](https://en-wiki.metin2.gameforge.com/index.php/Blessing_Scroll), [Alternative Drop](https://en-wiki.metin2.gameforge.com/index.php/Alternative_Drop); pt: [Drop Alternativo](https://pt-wiki.metin2.gameforge.com/index.php/Drop_Alternativo) |
| Materials of a map | The table "materials by map" of section 2 | en: the page of each material named there, such as [Clam](https://en-wiki.metin2.gameforge.com/index.php/Clam), [Magic Seeds](https://en-wiki.metin2.gameforge.com/index.php/Magic_Seeds) and [Quartz Sand](https://en-wiki.metin2.gameforge.com/index.php/Quartz_Sand) |

**No metin of a dungeon is covered today.** The script gives drops to the monsters that stand on a map of the data folder, and there every metin is on an open map. A dungeon that calls
metins with the same numbers would share these drops, so it has to say that they drop nothing, as the demon tower does (`levels-70-to-78.md`).

Where two readings were possible:

- **Spirit stones of the metins of 75, 80 and 85.** The pages of these metins said until February 2022 that they give none, or did not list them, and the page of the
  stones still says so. The list of metins and their own pages of today say that they do. The classic game is the first.
- **Skill books at level 75 to 89.** The metins of 75, 80 and 85 give none, by the wiki of 2010 and still by the page of the book today, so a player there goes down to the metins of 70 or up to the ones of 90.
- **Soul stones from metins of 40 or of 45.** The English page of 2010 begins its list at the metin of 45. The three pages of today begin at 40, and these tables follow them.
- **The scroll "from level 50"** is a level of the player. Here it is the level of the monster, which is the same for who hunts at their level.
- **Water Crystal** also falls from the Underworld Ice Splinters. In the data they have the level of another creature of the same cave, so the script cannot
  tell them apart, and only the golem gives it.

**Still different from the wiki.** These tables do it, a page of today says otherwise, and it was not changed:

- **Materials nobody owns** (11, such as pearls and fish bones) come from metins and bosses; by the wiki from fishing, the demon tower, the catacomb and the alchemist: [Clam](https://en-wiki.metin2.gameforge.com/index.php/Clam), [Demon's Keepsake](https://en-wiki.metin2.gameforge.com/index.php/Demon's_Keepsake).
- **The spiders of the caves** give the material of their cousins in the desert; their own pages list none: [Baby Poison Spider](https://en-wiki.metin2.gameforge.com/index.php/Baby_Poison_Spider).
- **Items that change or add bonuses** fall from strong knights, metins and bosses; by the wiki from boxes and one boss: [Enchant Item](https://en-wiki.metin2.gameforge.com/index.php/Enchant_Item).
- **Weapons of level 65 for a player from 75 up** fall by the level of the monster; by the wiki any monster can give one, from +4 to +6: [Alternative Drop](https://en-wiki.metin2.gameforge.com/index.php/Alternative_Drop).
- **Monsters of level 95 and up** outside the second floor of the Grotto of Exile give no material; the wiki lists some, for equipment above level 99, which nothing here gives: [Gnoll Warrior](https://en-wiki.metin2.gameforge.com/index.php/Gnoll_Warrior).

### 2.4 How long a skill takes, and why a soul stone every 6.7 hours

**Our choice, no public source.** The old target was one stone in 25 hours. This is the sum that replaced it.

**What a skill needs.** From Master 1 to Grand Master 1 it takes 55 good readings at 35 %, so 157 books. From Grand Master 1 to Perfect Master it takes ten
steps with the server's rules below. A step can succeed only from its earliest reading and is certain after its latest, and the readings are counted over the whole way,
not for each step. Every reading uses up the stone, also a failed one. On average it is **35 stones, and never more than 36**.

<!-- table: soul stone readings -->
| Step | G1 | G2 | G3 | G4 | G5 | G6 | G7 | G8 | G9 | G10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| one reading in | 3 | 3 | 5 | 5 | 7 | 7 | 10 | 10 | 10 | 20 |
| earliest reading | 1 | 1 | 1 | 2 | 2 | 3 | 3 | 4 | 5 | 6 |
| certain after | 5 | 7 | 9 | 11 | 13 | 15 | 20 | 25 | 30 | 35 |

**What gives stones.** Metins and bosses, and the prize of the demon tower (`levels-70-to-78.md`) where a server has it. The Soul Stone quest is how a stone is read: it gives none. No other quest gives one.

| | At one in 25 h | At one in 6.7 h |
|---|---:|---:|
| One skill, 35 stones, hunting | 876 h | **234 h** |
| Four main skills, 140 stones, hunting | 3,500 h | **934 h** |
| The same with the tower's two prizes every day (4 h of play a day): the old prize of 1/16 on the left, the new one of 1/13 on the right | 1,966 h | 743 h |

The way from 1 to 99 takes about 1,300 h, so at one in 25 hours nobody would have had a second perfect skill from hunting on that way: it was no real source.

**The new target follows the books.** The player's own class gets one book in an hour and a half (2.67 books of any class, one in four), so a skill takes 157 books, or 235 h, to reach
Grand Master 1, and four skills 940 h. This counts that books of the class are swapped one for one for the skill wanted. 235 hours for 35 stones is one in 6.7 hours, 0.15 an hour. So the second half of a skill takes as long as the first. Both come from the same metins in
the same hours, and what one does not need is for trade. The script stops if the two ways are more than 5 % apart.

**The other two brakes:**

- **The wait** is one for all skills, 8 to 12 hours: 35 readings take 14 days on average and 11 at the least; 140 take 58, and 46 at the least. For the books it is 18 to 30 hours for each skill, so 157 days, for all of them at the same time.
- **Rank points.** One skill costs about 72,000 points, or 144,000 with a negative rank, where they cost double. At 700 kills an hour a player gains about 170 points an hour with a positive
  rank and 850 with a negative one. So the points of one skill take from 170 to 420 h: who keeps a positive rank all the way waits
  for the points and not for the stones. At the best rate, a negative rank and 850 points
  an hour, a stone costs 144,000 / 35 = 4,100 points, or 4.8 hours of play. So a player who found more than one stone in 5 hours of play would not have the points to read them.
  The wait runs by the clock, also when one does not play, so it is no limit for each hour of play: it allows two or three readings a day.

## 3. What a player gets

From the hunting model of `game-loop-and-balance.md` (dedicated, the approved experience rates, the map it chooses at each level). **Metins and
bosses are not counted**, so real play gives more.

| Level | Kills per hour | Pieces | Materials with an owner | Blessing scrolls | Yang from monsters | Yang of the pieces at the NPC |
|---:|---:|---:|---:|---:|---:|---:|
| 10 | 1,076 | 16.3 | 7.7 | 0.0 | 25,900 | 9,500 |
| 20 | 1,118 | 9.2 | 4.4 | 0.0 | 17,000 | 6,400 |
| 30 | 999 | 12.1 | 5.4 | 0.0 | 42,500 | 17,500 |
| 40 | 848 | 9.8 | 5.3 | 0.0 | 65,700 | 28,400 |
| 50 | 663 | 3.5 | 6.2 | 1.2 | 120,900 | 48,900 |
| 60 | 613 | 2.2 | 5.2 | 1.1 | 170,300 | 53,100 |
| 70 | 786 | 2.0 | 4.8 | 1.0 | 155,800 | 48,400 |
| 75 | 796 | 1.2 | 2.7 | 0.5 | 96,500 | 31,900 |
| 80 | 577 | 0.8 | 4.4 | 0.9 | 197,400 | 14,000 |
| 90 | 618 | 0.3 | 4.0 | 0.8 | 209,500 | 4,300 |
| 95 | 626 | 0.3 | 3.5 | 0.7 | 181,900 | 3,800 |

**With the metins and bosses of the hour of section 2** (four and a half), of the level nearest to the player. "Before" is these tables until 27 Dec 2026, in the same hour.

| Level | Skill books, any class: before | after | Blessing scrolls: before | after | Soul stones: before | after | Spirit stones: before | after | Upgrade materials of any kind: before | after |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 30 | 3.4 | 2.0 | 0.5 | 0 | 0 | 0 | 2.4 | 2.4 | 7.7 | 6.5 |
| 50 | 4.1 | 2.0 | 1.9 | 1.2 | 0 | 0.15 | 2.4 | 2.4 | 10.6 | 9.3 |
| 75 | 3.4 | 0 | 1.2 | 0.6 | 0.16 | 0.15 | 2.4 | 0 | 6.3 | 5.7 |
| 95 | 4.0 | 2.7 | 1.5 | 0.8 | 0.20 | 0.15 | 2.4 | 2.4 | 3.1 | 6.6 |

At 75 the nearest metins are the ones that give no book and no spirit stone. Who wants them goes to the metins of 70, and finds 2.5 books and 2.2 stones an hour.

**Full set:**

| Set of level | Half the players have it at level | Hours, hunting only at that level (dedicated) | Casual |
|---:|---:|---:|---:|
| 10 | 24–25 | 14–17 | 26–30 |
| 20 | 26–27 | 14–18 | 27–33 |
| 30 | 29–30 | **8–10** | 13–16 |
| 40 | 39–40 | 16–18 | 23–25 |
| 50 | 52 | **92–95** | 153–159 |
| 75 | 77 (shaman 68) | not on the map of that level (section 3.1) | — |
| 90 | 89–90 | **300–314** | 519–543 |

The range is between classes. What it means:

- **From 30 on the set comes with the level**, with no need to stop and hunt for it. "Hours at that level" is for who does not go on: at 50 most of the
  set comes from the stronger monsters of the next levels.
- **At 10 and 20 it comes later, and that is right**: the way from 10 to 20 takes two hours. The first pieces are the shops'.
- **The set of 90 takes about 300 h**, against the 740 h from 90 to 99. Metins and bosses shorten it: each boss gives three pieces.
- **The shaman's set of 75 is easier** because there is no ordinary fan of that level: the best is the one of 65.
- **Blessing scrolls** come about one per hour from 50 on, as proposed in section 3.5 of the balance document, and none before.
- **A +7 made alone at the blacksmith** takes 36 h with the sword of level 30, 45 h with the one of 40, but 480 h with the one of 50 and
  1,350 h with the one of 60, because from 45 up it takes 55 swords. There, scrolls and trade are the way: 50 scrolls are about 50 h.
- **Skill books** come from metins only: two an hour up to level 59 and 2.7 after, of eight branches. A quarter are of the player's own class: one every two hours, and one
  every hour and a half after. Who breaks no metins finds none, and buys them.
- **Yang:** the pieces sold to the NPC add 25 to 40 % up to 70 and little after.
- **Upgrade materials:** the 81 that equipment up to level 99 asks for all have a source. For 70 of them it is a monster on the maps; 11 come from
  metins and bosses. The Grotto of Exile gives materials all the way, and the maps of level 95 and up none.
- **The experience does not change**: no table here touches it.

A special weapon of level 30, at four metins and half a boss per hour: one of any kind every 31 h. The others, one in 60 bosses.

### 3.1 The hole from 70 to 78 (BAL-12)

From 70 to 77 a player spends 183 h, against 40 h from 60 to 69. The best experience a lone player can reach is still the second floor of the Spider Dungeon, whose monsters are
8 to 17 levels below. So the experience falls from 8.6 M per hour at 72 to 3.0 M at 77, and so do the drops.

**What the tables can do.** The red forest (monsters of level 74 to 82, map `metin2_map_trent02`) is the right place and nobody would go there for the experience.
At level 76, per hour:

| | Experience at 75 | Experience at 77 | Pieces of level 65 or more | Blessing scrolls | Materials with an owner | Yang |
|---|---:|---:|---:|---:|---:|---:|
| Spider Dungeon 2 | 5.4 M | 3.0 M | 0.35 | 0.4 | 2.1 | 62,000 |
| Red forest | 3.8 M | 3.6 M | 1.1 | 1.1 | 5.8 | 278,000 |

It gives three times the things and more than four times the yang, and from 77 also more experience. It is where the weapon of level 75 is found, and its metins
of level 90 give skill books and spirit stones (the ones of 85 give neither). So the hole stops being empty: the player chooses between levelling and getting ready.

**What needs new content.** The 183 hours. No table of drops shortens them, and a rate would change the approved pace everywhere. It takes a map or dungeon with
monsters of level 72 to 78 that give the experience of their level, as BAL-12 says. These hours count groups of the second floor of the Spider Dungeon whose leader is a monster that does not exist. A data folder without them gives 154 h from 70 to 77
and 1,267 h to 99, instead of 183 and 1,299. A party can already do better: the first floor of the Grotto of Exile
(monsters of 81 to 89) gives 13 to 15 M per hour at 72 to 77, but it is too dangerous for one player alone.

## 4. How it was checked

- `drop_tables.py` stops, and writes nothing, if an item does not exist, if a piece is above the level of its monster, if a special weapon falls
  from an ordinary monster, if a chance is above one, if a set comes later than the table demands, if a shop does not fit in its window or if its keeper does
  not exist.
- It also stops if a chance is so small that the server would never draw it (under 1 in 4,000,000 for one item) or would be written as 0, which
  makes the server refuse to load. It then says the line and the column of this document.
- **1.2 million kills by the server's own code**, 100,000 in each ten levels (`DropTablesSimulationTests`): the monsters are hit, die and drop as in the game.
  What fell, of each kind and in each ten levels, is within 7 % of this document (most within 3 %), and the yang within 3 %, with the server reading
  the monster table that `--yang` wrote. To repeat it
  on any data folder:

```shell
DROP_TABLES_DATA=<server>/data DROP_TABLES_COUNTS=counts.tsv dotnet test --project src/Tests/Game.Tests --filter-class Game.Tests.DropTablesSimulationTests
python -I tools/analysis/drop_tables.py --data <server>/data --counts counts.tsv
```

- **The hourly targets, two ways.** The script counts what an hour gives with the monsters that stand on the hunting maps, by ten levels, and stops if it is more than 10 %
  away from the table "hourly targets". `AnHour_GivesTheTargetsOfTheDocument` reads the same tables of this document and kills 100,000 made-up monsters for each range of
  levels by the server's own code. It needs no data folder, so it runs in every build.
- **Nobody gains by buying from an NPC and selling to an NPC.** For every thing of every shop in the folder, the script looks for the best way to sell it: as it is, or upgraded to
  any level, at the blacksmith or with scrolls, with the real chances and fees, and with materials and scrolls counted as free. It stops if any of them
  gives more on average than the thing cost. Today the best return is 28 % of the price.
- What **falls** can be worth more upgraded before it is sold. The check says so without stopping: helmets of level 41 and up, by 160 to 840 yang, and the special dagger of
  level 70, which an NPC buys for 432,000 as it falls and for 610,000 on average after four upgrades. Each of those falls from one boss in 360.
- The three files were read with the server's own loaders (`pallasite-wiki-export`): the shops have everything at the right price. On six maps
  1,860 items can be had, counting what the blacksmith makes of them, against 86.
- (Measured before 27 Dec 2026. The common monsters have fewer lines since then.) **One click on a monster sends the client one packet of 14 bytes for each line**: 56 for the wild dog, about 76 for most, up to 257 for a boss of level 42 and
  318 for the great metins. Some items are there twice, because the second and third piece of a boss are drawn apart. To be tried in the client.

## 5. What is missing around it

| What | Why it matters | Who |
|---|---|---|
| **A warning at the start of the server** when no monster has yang | Worth it: one line in the log, once, after the monster table is read. The server runs without a single error in that state, and nobody notices until the players have no yang | gameplay-engineer |
| **Boxes** | The server opens them (`item-boxes.md`); the groups of the boss boxes are still to be written (section 2) | balance-designer |
| **Leadership books** | The attack bonus of a party depends on that skill, and the server does not read those books yet. When it does, they come in here | gameplay-engineer |
| **The demon tower and other dungeons** | Their monsters are on no map, so they are not covered. Their materials come from metins for now | with the dungeons |

What stays without a source on purpose: costumes, mounts, pets, event items and Dragon stones.

## 6. For the owner to decide, and decided

1. **Special weapons.** Those of level 30 only from bosses (1 in 40), metins (1 in 200) and, very rarely, strong knights (1 in 2,000); the others,
   one in 60 bosses? *Recommendation: yes.* It keeps them a prize that is worth a trade, as in the old days.
2. **Village shops.** Sell potions, arrows, and weapons and armors +0 up to level 20, and nothing above?
   *Recommendation: yes.* The first hours do not depend on luck, and from there on the equipment comes from hunting and from other players.
3. **Blessing scrolls. Decided on 27 Dec 2026:** one per hour from level 50, and none before, where the blacksmith alone is enough to reach +7.
   The team settled it, under the owner's rule that recommendations are settled by the team. The level is the one of the wiki (section 2.3); how many is our choice.
