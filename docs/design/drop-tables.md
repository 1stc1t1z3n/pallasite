# Drop tables (BAL-09)

Author: `balance-designer`, 22 Dec 2026. State: **design, first part: monsters of level 1 to 45, for players of level 1 to 40**. The rest
follows with the same rules.

Today almost nothing can be found: by the server's data, 86 of 5,811 items have a source. This document says what falls, from
whom and how often. **The tables here are the source**: `drop_tables.py` reads the ones marked `table:` and writes the server's
file from them. To change a chance, change it here and run the script; the written file is never edited.

```shell
python -I docs/design/drop_tables.py --share <server>/share --refine <data>/refine_proto.txt --out <data folder>
```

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
2. **Every creature has its own.** The kinds of equipment and the skill books are dealt to the common creatures of each ten levels.
   A creature gives everything, but its favourite kinds four times more often, and those also in the family before. It is what made
   players say "for that, go to the tigers".
3. **Stronger monsters give more**: strong pawns, knights and strong knights, then metins and bosses.
4. **Pieces fall low**, from +0 to +2 from monsters, up to +4 from metins and +5 from bosses. Going up is the blacksmith's work.
5. **Upgrade materials fall from the monster that owns them** in the server's data: the bear's from bears. The ones that no monster on
   the maps owns, such as the pearls, come from metins and bosses.
6. **The special weapons of level 30** are a prize. They never fall from an ordinary monster.
7. **The level difference applies to everything**, with the table the server already has: hunting far below one's level gives little.

## 2. The numbers

**Pieces per kill**, with the player at the monster's level. `1/100` is one in a hundred kills; `1.5` is one always and another half
of the times; "Count" is how many come together.

<!-- table: chances -->
| Item | Monsters of level | Count | Pawn | Strong pawn | Knight | Strong knight | Metin | Boss |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| equipment | 1–45 | 1 | 1/100 | 1/80 | 1/60 | 1/15 | 1.5 | 3 |
| own material | 1–45 | 1 | 1/150 | 1/120 | 1/90 | 1/30 | — | 2 |
| material without a monster | 25–45 | 1 | — | — | — | — | 1/3 | 1 |
| red potion | 1–45 | 2 | 1/40 | 1/40 | 1/30 | 1/10 | 1 | 1 |
| blue potion | 1–45 | 2 | 1/80 | 1/80 | 1/60 | 1/20 | 1 | 1 |
| skill book | 20–45 | 1 | 1/600 | 1/450 | 1/300 | 1/100 | 1/5 | 1 |
| blessing scroll | 30–45 | 1 | 1/3,000 | 1/2,500 | 1/2,000 | 1/600 | 1/30 | 1/5 |
| green change | 10–45 | 1 | — | — | — | 1/80 | 1/5 | 1/2 |
| green add | 10–45 | 1 | — | — | — | 1/120 | 1/8 | 1/3 |
| special weapon of level 30 | 30–45 | 1 | — | — | — | 1/2,000 | 1/200 | 1/40 |

- **Equipment** is one draw: the kind first, then the upgrade level.
- **A skill book** is of the two branches or so the creature was dealt; metins and strong knights give any. Only the books of the first five or six
  skills of each branch, not the later ones.
- **Potions** follow the level of the monster: small, medium, large.
- **Green change and green add** are the items that change and add bonuses on pieces up to level 40. They are the only two the script has by
  number (71151 and 71152), because the server's own code knows them by number too.
- **Spirit stones** are not here: metins from 25 up give one 60 % of the times by the server's configuration, and that stays.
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

<!-- table: potions -->
| Monsters of level | Step |
|---|---:|
| 1–19 | 1 |
| 20–39 | 2 |
| 40–45 | 3 |

**How the kinds are dealt:**

<!-- table: dealing -->
| What | Value |
|---|---:|
| creatures that favour each kind of equipment | 2 |
| times a favourite kind is likelier | 4 |
| older family, share of a favourite kind | 0.3 |
| creatures that give the books of each branch | 2 |

**What the check demands:**

<!-- table: set targets -->
| Set of level | Half have it by level |
|---:|---:|
| 10 | 26 |
| 20 | 28 |
| 30 | 32 |
| 40 | 42 |

A full set is eight pieces the class can use: weapon, armor, helmet, shield, bracelet, shoes, necklace and earrings, each of the best
family of that level or better.

## 3. What a player gets

From the hunting model of `game-loop-and-balance.md` (dedicated, ×2.5 experience, the map it chooses at each level). **Metins and bosses are
not counted**, so real play gives more.

| Level | Kills per hour | Pieces | Own materials | Skill books | Blessing scrolls | Yang from monsters | Yang of the pieces at the NPC |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 10 | 1,076 | 16 | 8 | 1.1 | 0 | 24,400 | 9,400 |
| 20 | 1,118 | 9 | 5 | 0.8 | 0 | 15,800 | 6,400 |
| 25 | 984 | 15 | 8 | 2.5 | 0.3 | 53,700 | 21,200 |
| 30 | 999 | 12 | 7 | 2.1 | 0.2 | 44,700 | 17,900 |
| 35 | 812 | 10 | 4 | 1.7 | 0.3 | 82,200 | 19,400 |
| 40 | 848 | 9 | 4 | 1.5 | 0.3 | 71,800 | 17,100 |

**Full set:**

| Set of level | Half the players have it at level | Hours, hunting only at that level (dedicated) | Casual |
|---:|---:|---:|---:|
| 10 | 24–25 | 14–17 | 26–30 |
| 20 | 26–27 | 14–18 | 27–33 |
| 30 | 29–30 | **8–10** | 13–16 |
| 40 | 39–41 | **14–18** | 21–25 |

The range is between classes. What it means:

- **At 30 and 40 the set comes with the level**, with no need to stop and hunt for it.
- **At 10 and 20 it does not, and that is right**: the way from 10 to 20 takes two hours. The first pieces are the shops' (section 5).
- **The best sword of level 30 to +7** takes 8.2 of them at the blacksmith, 36 h for one player alone at 0.22 per hour. Trading with
  others, metins and the scrolls shorten it. At level 40, 83 h: this is where trade between players begins.
- **Skill books:** two per hour at 25 to 30, of eight branches, is one of the player's own class every two hours, the target of section 5.2 of the
  balance document. One can be read per day or so, so the rest is for selling.
- **Yang:** the pieces sold to the NPC add 25 to 40 % to what the monsters give. In the 17 h to level 40 that is about 0.28 M,
  over 0.9 M from the monsters: about what one +7 of level 25 costs (0.3 M). To watch in the telemetry of section 5.4.
- **The experience does not change**: no table here touches it.
- **Upgrade materials:** of the 43 that pieces up to level 40 ask for, 35 now have a source. The other 8 belong to monsters above 45 and
  come with the second part: one is first asked for at +7, the rest at +8 and +9. Up to +6 nothing is missing.

A special weapon of level 30, at one metin and one boss per hour: one of any kind every 33 h, one of a given kind every 200 h.

## 4. How it was checked

- `drop_tables.py` stops, and writes nothing, if an item does not exist, if a piece is above the level of its monster, if a special weapon falls
  from an ordinary monster, if a chance is above one, or if a set comes later than the table demands.
- It also stops if a chance is so small that the server would never draw it (under 1 in 4,000,000 for one item) or would be written as 0, which
  makes the server refuse to load. It then says the line and the column of this document.
- The written file was read with the server's own loaders (`pallasite-wiki-export`, two maps): it loads with no warning about it, and the
  chance the server gives each of 8,868 pairs of monster and item is the script's to within 0.1 %. With the same data the items that can be had
  go from 86 to more than 1,200, counting what the blacksmith makes of them.
- A monster can have up to 161 different lines, because each upgrade level is an item. A click on it sends the client one small packet for
  each; the engineer should see that its window copes.

## 5. What is missing around it

| What | Why it matters | Who |
|---|---|---|
| **The monsters give no yang** | In the monster table the server reads, the yang of every monster is 0. The text version of the same data has it. Until it is corrected, the yang column above does not exist and the economy has no source but the NPC | gameplay-engineer |
| **The shops of the villages** | The weapon, armor and general stores are missing from the data, so nobody sells potions, arrows or a first weapon. An archer shoots thousands of arrows per hour: no drop can feed that | game-designer and balance-designer |
| **Boxes** | Rule of section 2 | gameplay-engineer |

## 6. For the owner to decide

1. **Special weapons of level 30.** Only from bosses (1 in 40), metins (1 in 200) and, very rarely, strong knights (1 in 2,000)?
   *Recommendation: yes.* It keeps them a prize that is worth a trade, as in the old days.
2. **Village shops.** Sell potions, arrows, and weapons and armors +0 up to level 20, and nothing above?
   *Recommendation: yes.* The first hours do not depend on luck, and from there on the equipment comes from hunting and from other players.
3. **Blessing scrolls.** Already asked: one per hour from level 45. These tables keep one every 3 to 4 h from 30 to 44, where the blacksmith alone is
   enough to reach +7. *Recommendation: yes to both.*
