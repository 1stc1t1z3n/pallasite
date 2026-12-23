# The horse

Author: `game-designer`, 23 Dec 2026. State: **design**; three choices are decided for now (section 4). Nothing here is built.
Classic facts: the official wiki ([Horse](https://en-wiki.metin2.gameforge.com/index.php/Horse)) and the [horse guide](https://gameforge.com/en-GB/games/metin2-horse-guide.html). What came after the classic game is left out. **(ours)** marks what they do not say.

## 1. The rules

At 25 one earns a horse. It runs 2.6 times as fast as a person **(ours: the wiki gives no number)**, fights from 35 and uses skills from 50.

| Horse | Levels | Character | Test, 30 minutes | Pays | Can |
|---|---|---:|---|---|---|
| for hire | — | 10 | none; a ticket at the Stable Boy, 10 minutes | the ticket | ride |
| **Beginner** | 1–10 | 25 | 20 Savage Archers (503), own kills only | 1 medal, 100,000 yang | ride |
| **War** | 11–20 | 35 | 100 Scorpion or Serpent Archers (2105, 2107); the party's kills count if its leader takes the test | 1 medal, 500,000 | and hit |
| **Military** | 21–30 | 50 | 300 Demon Archers (1002), the same party rule | 1 medal, 1,000,000 | and use riding skills |

- **After a won test** the Stable Boy (20349) needs a day to make the seal: Horse Picture 50051, Armed Horse Book 50052, Military Horse Book 50053.
- **Each level between** costs one medal (50050), one test, **one test a day**, failed or not. Getting off fails it. 2–10: ride to 1 to 5 marked places. 12–20: kill 5 to 20 of one strong monster from the saddle. 22–30: the same, harder **(ours)**.
- Medals are for the three monkey caves, the revival herbs for their bosses. **No table drops either today.** The monsters of the tests are data, not code: a server that does not have a map open (1002 lives in the demon tower) names others.

**The ticket** (built in piece 4): a click on the Stable Boy offers it; the answer asks everything again (near, level, no horse of his own, no ticket running, yang, nothing open) and takes 2,000 Yang once; he is put on the horse and the ride ends 10 minutes after the hire. Two clicks in that time charge one ticket; getting off and on again by the key is free until it ends. A hired horse has no bars (`horse_state 1 3 3`) and no tiredness. The ticket is saved with the affects (a row with the seconds left, written in one unit with the yang): a warp or a login does not take it, the clock stands still while he is away, and he comes back on foot and mounts by the key until the time ends. Options `Game:Horse:Ticket*` and `StableBoyVnum`.

**The fight in the saddle** (built in piece 5): a normal hit or an arrow from a beginner's (1 to 10) or a hired horse is refused; from level 11 it lands. The pace is the riding motion's own time (`pc/<race>/horse_<weapon>/combo_NN.msa`, `DirectInputTime`, as on foot) with the classic's 50 more points of attack speed; a weapon without riding motions in the data (the bow in ours) keeps its foot step. The reach is the foot one (300). The horse's STR, DEX, VIT and INT (`HorseRules.Stats`) count only above the rider's own, for the attack and the defence; never for the life or to wear a piece. The attack grade is `AttackGrade` with the horse level, unchanged. The horse's stats are a floor for the body: the larger of his own base and the horse's, then what he wears and eats (strength, dexterity) on top, up to 255 **(ours)**. The horse's dexterity also raises the chance to hit and to evade, as in the classic game. **On foot skills are refused in the saddle (built in piece 5)**: every active skill, the buffs on oneself included (the page is silent on them, so refused **(ours)**), and a hit of a skill used on foot that arrives after he mounted; nothing is spent and no abuse is counted. Poison and fire already burning go on. The riding skills get their exception in piece 10. **What the doubling gives**: a warrior of level 50 with 60 strength has attack grade 220 on foot and 452 on a horse of level 30 (the horse's 63 above his 60), pinned in `AttackGradeTests`. The limits to wear a piece count what he wears and eats, never the horse's stats; the stat commands count his own points. If the horse's level changes under a rider, the defence is worked out again at that moment.

**The called horse** (built in piece 6): a seal (50051 to 50053) used from the bag or the quick bar costs 100, 200 or 300 SP by the horse's kind, whether it comes or not, and is not used up; the chance is 10 % without Horse Summon and 15 + 85 x (level - 1) / 9 percent at its levels 1 to 10 (the manual 50061 is not built yet). It is a creature of type HORSE with the name "Name's horse", in the grid like any entity: **it costs nothing while the owner stands** and is walked only when he is more than 3 m away (one step at most every half second, to 1.5 m short of him); farther than 30 m (a push, a dash) it is put beside him: it leaves the view of those who saw the old place and comes into the view of those who see the new one (one who sees both gets it removed and shown again). Whoever comes into view sees it where it is. Nobody can hit it, target it with a skill or push it. One for each player; gone at logout, a warp, death, a copy or a match, when he mounts, and at Ctrl+B (`/user_horse_back`, which also gets him off). **Mounting needs the called horse within 3 m**, by the key or by a click on it: otherwise "Call your horse first." or "Your horse is too far away.". A character who has a horse but no seal cannot mount by the key. The hired horse needs none, and the staff's `/ride` mounts from anywhere. The seal calls again 3 seconds after a call that succeeded (`Game:Horse:CallPauseSeconds`), with a word.

**Calling and sending away.** The seal calls it (100, 200 or 300 SP by kind; the seal is not used up). Chance 10 % without the skill Horse Summon (131), 15 to 100 % at levels 1 to 10, raised with a manual (50061). It comes beside its owner and follows. One mounts within 3 m of it, if neither is dead. It goes home when the owner logs out, changes map or dies **(ours, like the 3 m)**.

**Hunger, food and the herb** (built in piece 7): the hours of the horse's life run while it is outside, ridden or called, and stop at home. The called horse that starves goes home with "Your horse died of hunger."; a dead horse cannot be called or mounted. A food of its kind (hay for levels 1 to 10, carrot for 11 to 20, red ginseng for 21 to 30), used from the bag or fed with Ctrl+F (`/user_horse_feed`, the first suitable food of the bag), gives back one point and starts the hours again, in one unit with the item; the wrong food, a full horse, a dead one and no food are each refused with a word and nothing is used up. The herb of the kind (50057 to 50059) is not eaten: the Stable Boy's third answer, "Revive my horse", uses one and fills both bars, once. In the stable no time passes.

**Keys, as in the classic game:** mount and dismount **Ctrl+G or Ctrl+H**, both; send away Ctrl+B; feed Ctrl+F. Calling has no key: one uses the seal, from the bag or the quick bar.

**Life.** Two bars of 0 to 3: health and stamina. Time out of the stable lowers health; riding lowers stamina, standing gives it back. Stamina 0: it throws the rider off and rests. Food by kind: hay 50054, carrot 50055, red ginseng 50056. **It only dies of hunger**: monsters and players hurt the rider, never the horse. A dead one cannot be called; the Stable Boy revives it for the herb of its kind (50057, 50058, 50059). In the stable no time passes **(ours)**.

**Fighting on it.**
- Beginner: no hit at all. War: normal hits with every weapon of the class (sword, two-handed, daggers, bow, bell, fan), combo of 3. Military: also Horseback Slash 137 (from 50), Stump 138 (52), Power Wave 139 (55) and, ninja with a bow, Arrow Storm 140 (50). Their points come from riding manuals (50060), up to M1.
- **On foot skills are refused in the saddle, riding skills on foot.**
- The horse has its own STR, DEX, VIT and INT by level; each counts only where it is above the rider's. `AttackGrade` already adds 1/30 of the attack a horse level (1/60 for a weapon sura), so a level 30 horse **doubles** it: to be checked before piece 5.

**Refused in the saddle:** opening a private shop, visiting another's private shop, trade, storage, NPC shops, the blacksmith, the sash, mining, fishing, polymorph. **No horse at all:** arena matches and copies of a map (dungeons). Who is put into one while riding gets off first and the horse goes home, in the one place that puts a player into a copy. Guild wars, duels and caves: allowed, as in the classic game. The market is allowed everywhere, the saddle included. **Mounting is refused while any of these windows is open** (trade, NPC shop, own or visited private shop, storage, sash, upgrade, a trade or a reward still being written), so what was opened on foot cannot be used from the saddle; and inside a copy of a map only, not in a village while the place for a return is kept.

**Change of map** (warp, teleporter, portal; same core or another): the horse, called or ridden, goes home unharmed, one arrives on foot and calls it again. A test under way fails (the wiki says so of the teleporter). For the horse itself the English, Portuguese and German wikis say nothing: the rule is **ours**.

**Mounting after a PvP hit** is allowed: none of those pages has a refusal. An option, `Game:Horse:MountAfterPvpHitSeconds`, is 0 by default; above 0, mounting is refused for so many seconds after a hit given to or taken from a player. Same line in `pvp-modes.md`.

**What others see.** A called horse is a creature with "Name's horse", or the name given for a sugar bought with yang; it cannot be attacked. Mounted, it disappears and the rider carries its number: 20101–20103 beginner, 20104–20106 war, 20107–20109 military; the three coats say no guild, member or leader.

**Speed rule:** in the saddle the movement check allows 2.6 times the speed on foot without any bonus; the bonus of speed from potions and skills does not count while riding (nor for the step under way when he gets off), so the most is 2.6 and never 5.2 times **(ours; the classic rule could not be found out)**.

**What the server checks:** level, kind and place at every mount, hit and skill; speed and reach of the riding motion; two seconds between mounting and dismounting **(ours)**; food and medals taken in one unit with what they give.

**Saved, as columns of the player's row, in the player's snapshot** (ADR-004: same queue, session number and transaction as the food, medals and yang): horse level, name and until when, day of the last test, health, stamina, and **since when it is out**. Health is the saved value less the time out, worked out when read; stamina the same, from when he got on or off. Nothing is counted down on the tick: one event waits for the next change of a bar. A login finds the horse at home, its health counted up to the last save. The test is a quest state. One logs in on foot.

## 2. What the client needs

No new packet. GC: `CharacterInfo` 0x88 and `CharacterUpdate` 0x13 (`MountVnum` exists, always 0 today); `SpawnCharacter` 0x01, `RemoveCharacter` 0x02 and `CharacterMoveOut` 0x03 (the called horse, type `HORSE`, 8); `CharacterPoints` 0x10 (riding points, 113); `SkillLevels` 0x4C; `ChatOutcoming` 0x04 as a command: `horse_state <level> <health> <stamina>`, `hide_horse_state`.
**Numbers in `horse_state`** (built in 2a): `<level>` is the horse's own level, 1 to 30 (0 would mean no horse and takes the icon away; the client works the kind out itself: 1 to 10, 11 to 20, 21 to 30); `<health>` and `<stamina>` are the bars 0 to 3, health 0 is dead, stamina 0 is up to 10 % (`horse-numbers.md`, section 1). The server sends it when he gets on and `hide_horse_state` when he gets off. It is sent again, once a second at most, when one of the two bars changes level. At the mount the rider also gets `horse_speed <percent>` (the option `Game:Horse:SpeedPercent`, 260): the client cannot know it and walks its own steps at that speed; the others need nothing, their steps carry a duration. The original client ignores a command it does not know, so `horse_speed` is harmless there.
CG: `ChatIncoming` 0x03 (`/user_horse_ride`, `/user_horse_back`, `/user_horse_feed`; `/ride` and `/unmount` for the other key); `ClickNpc` 0x1A, `ItemGive` 0x53, `Attack` 0x02 and `PlayerUseSkill` 0x34 as today.

**The quests need** QM-04 (`kill` with the party, `use`, `levelup`) and two events of ours, `mount` and `dismount`; QM-08 (30 minutes, a day); QM-06 (letter and counter); QM-07 (arrow and "arrived") for levels 2 to 10. Not QM-05: medals are ordinary drops.

## 3. The pieces

| # | Piece | Size | Needs | Accepted when |
|---:|---|---|---|---|
| 1 | The client has models and riding motions | M | — | each character is seen riding each kind |
| 2a | **Ride, state** (`persistence-engineer`, `gameplay-engineer`): the columns and their migration on the three databases, `/horse <level>` for staff, mount and dismount, `MountVnum` | M | — | byte test of `CharacterInfo` and `CharacterUpdate` with a number that is not 0; two bots: B sees A's number come and go; on foot after a login, a warp, a teleporter and a portal, on the same core and on another; an old session writes nothing |
| 2b | **Ride, speed** (`security-engineer` reviews): the movement check takes the riding speed, and the two seconds | S to M | 2a | riding at horse speed is not corrected; one step above it is; on foot again from the tick he gets off; a second mount within 2 s is refused |
| 2c | **Ride, refusals** (`gameplay-engineer`; `security-engineer` reviews): each in its own handler; off the horse where `World.Places` puts a player into a copy (`PutAtEntry`, `PlaceAt`), not in each caller; the PvP option | M | 2a | a test for each refusal of section 1; put into a dungeon and into a match while riding, A stands on foot; the option at 0 mounts right after a hit, at 5 refuses at 4 s and mounts at 5 |
| 3 | Client: rider, keys, the state icon | M | 1, 2a, 2b | **the owner rides across a map** |
| 4 | The ticket at the Stable Boy, from 10 | S | 2c | at 9 refused; at 10 rides, off after 10 minutes; two clicks charge one ticket |
| 5 | **Fight**: riding attack motions in server and client, hits by kind, stats and attack | M | 3 | level 10: hit refused; level 11: hits, at the pace of its motion; attack equals the table of `AttackGradeTests` |
| 6 | The called horse: seal, chance, follower, send away | M | 2c | fixed dice at 10 %: refused, then comes, SP gone both times; follows; gone at logout, map change and death |
| 7 | Hunger, food, death, revival | S | 6 | false clock: hungry, dead, not called; the wrong food is refused; the right herb revives once |
| 8 | First horse at 25 | M | 6, QM-04, QM-08 | 19 kills nothing, 20 in 30 minutes pass; a friend's kill does not count; the seal a day later; a full bag loses nothing |
| 9 | Levels 2–10 and 11–20, medals in the caves | M | 5, 8, QM-06, QM-07 | a test a day; getting off fails it; the medal is taken once |
| 10 | Military, riding skills, 21–30 | M | 9 | 137 on foot refused, a foot skill in the saddle refused; 140 without a bow refused |

After 3 there is something to show; after 5, a mounted fight. F2-06 (mount costume) and F2-14 (pet) reuse the follower.

**From the `balance-designer`:** (1) seconds of riding and of life for each bar and level, and what one food gives back; (2) attack and the four stats by horse level, with mounted against on foot at 35, 50 and 75, against monsters **and players** (before piece 5); (3) chance of a medal and of a herb, for about one medal a day of cave; (4) whether 100,000, 500,000 and 1,000,000 yang are right for our income at 25, 35 and 50; price of ticket, food and sugar; (5) monsters and counts for 12–30, on open maps; (6) what 2.6 times the speed does to experience an hour.

## 4. Decided for now (may change on the owner's word)

1. **The horse stops at level 30.** So did the classic one; today's 40, passive skills and Gaya came later.
2. **Medals come only from the monkey caves, one test a day.** Never in a shop. Level 30 takes a month at least, and the caves have a reason to be full.
3. **No horse in dungeons and arenas.** It is allowed everywhere else, guild wars included. The original allowed it in the tower; our dungeons are measured on foot, and one who rides past everything breaks a floor.
