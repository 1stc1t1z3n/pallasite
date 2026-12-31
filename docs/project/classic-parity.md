# Parity with the classic game

Owner: `qa-automation`. Sources read on 26 Dec 2026.

This page says, rule by rule, what the classic game does, where that is known from, what our server does **by default**,
and which test proves it. "Is the base proven against the original?" Today the answer is: only in part. To count the rows by
state, search for the state between `| ` and ` |`; no total is kept here, as every change of a row had to change it too.

## How to read it

The short name in the Source column is a link to the page.

| State | Meaning |
|---|---|
| PROVEN | A public source gives the number, we do the same, and a test compares against the source's number |
| CONFIRMED | A public page confirms it, and our code was read against it |
| TESTED | A test pins what we do, but no source gives the number it pins |
| DIFFERENT ON PURPOSE | A decision, written where the row says |
| WRONG | A public source or our own check says otherwise |
| MISSING | The server does not have the rule |
| not public | No public page gives the number; the operator's data or our choice decides |
| UNKNOWN | No reliable answer. A test of ours may still pin our choice |

- The sources are public wikis and player guides. Most describe **today's** game, which is not always the classic one. A
  WRONG against such a page is a lead for the owner to decide, not an order to change: combat and pace do not change
  without the owner.
- "By default" is the code's default. Where the shipped configuration differs, the row says so.
- Numbers that the server reads from the operator's data files (monsters, items, skills, upgrade chances) are not in this
  repository, so nothing here can prove them.
- `S/` is `src/Libraries/Game.Server/`. `CP` is `src/Tests/Game.Tests/PlayerUtils/ClassicParityTests.cs`. Other test names are
  classes of `src/Tests/Game.Tests` unless they start with `E2E/`.
- Off by default: monster regeneration, dynamic respawn, and the PvP
  modes in code (the shipped configuration turns the modes on). All rates are x1.

## 1. Characters: stats, HP and SP, points

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Start STR/VIT/DEX/INT: warrior, ninja, sura, shaman | 6/4/3/3, 4/3/6/3, 5/3/3/5, 3/4/3/6 | [status] | `S/Extensions/ConfigurationExtensions.cs:27` | CP `StartingStats` | PROVEN |
| HP a point of VIT, SP a point of INT, the start points too | 40 and 20 | [status] | `S/World/Entities/PlayerEntity.cs:527` | CP `StartingStats` | PROVEN |
| Base HP and SP before VIT and INT | HP 600, 650, 650, 700; SP 200 | no public source | `S/Extensions/ConfigurationExtensions.cs:31` | CP `HpAndSp_AtTheStartAndALevel` | TESTED |
| HP and SP gained a level | 36 to 44 HP and 18 to 22 SP, drawn once and kept | no public source | `S/World/Entities/PlayerEntity.cs:833` | CP `HpAndSp_AtTheStartAndALevel` | TESTED |
| Status points | 1 a quarter of the level (its experience divided by four; rounded down: no public source), the fourth quarter levels up; none after level 90 | [exp], [status] | `S/StatusPointRules.cs:7` | CP `StatusPoints` | PROVEN |
| Each quarter of a level refills HP and SP | yes | no public source | `S/World/Entities/PlayerEntity.cs:3320` | `KillExperiencePacketTests` (the points are sent) | TESTED |
| The flash of a level and of each quarter | seen by the player and by those near; a level that is given, by him alone | no public source; those near at a quarter is our choice | one message a level and one a quarter; `S/World/Entities/PlayerEntity.cs` (`ShowPoint`) | `KillExperiencePacketTests`, `E2E/Content/SmallAnswersTests` | TESTED |
| Most a stat can be raised | 90, the start value included | no public source | `S/Commands/StatValCommand.cs:18` | CP `OtherConfirmedNumbers` | TESTED |
| Taking points back (`/stat-`) | one a reset item, never below the start, not while transformed | no public source | `S/Commands/StatMinusCommand.cs:12` | `CommandTests` | TESTED |
| Spending several points with one command | the classic command spends one | no public source | any count up to what is left (the server's own choice); `S/Commands/StatValCommand.cs` | `CommandTests` | DIFFERENT ON PURPOSE |
| Skill points | 4 at level 5, then 1 a level (level - 1 in all) | [exp] | `S/Skills/PlayerSkills.cs:184` | `ClearSkillsTests.AReset_LeavesLevelLessOnePoints` | PROVEN |
| Support skill points | 1 a level from level 10 | no public source | worked out from the level less the levels spent on support skills, so a level gained alone gives one; `S/Skills/PlayerSkills.cs:199`, `S/World/Entities/PlayerEntity.cs:3633` | `CommandTests.SupportPoints_AreOneForEachLevelFromTen_WhetherTheLevelsComeOneByOneOrTogether`, `CommandTests.ASupportPoint_IsSpentByLearning_AndTheClientIsToldAsync`, `E2E/PlayerUtils/LevelUpPointsTests` | TESTED |
| Lycan class | a fifth class of today's game | [status] | there with `Game:Lycan:Enabled`, off by default: four classes | `LycanRulesTests`, `LycanSkillsTests`, `E2E/PlayerUtils/LycanTests` | DIFFERENT ON PURPOSE |

## 2. Combat

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Attack of warrior and sura | 2 a point of STR | [status] | `S/World/Entities/PlayerEntity.cs:2920` | CP `WarriorAndSura_GainTwoAttackForEachStrength` | PROVEN |
| Attack of each class, on foot and riding | 2 x level + (4 STR + 2 DEX) / 3 for the ninja, INT in place of DEX for the shaman, 2 STR for the others; riding adds by the horse level (public pages disagree) | no public source | `S/World/Entities/PlayerEntity.cs:2920` | CP `AttackGradeByClass` | TESTED |
| Defence without armour | level + 0.8 VIT, cut down (public pages disagree) | no public source | `S/World/Entities/PlayerEntity.cs:2441` | CP `DefenceWithoutArmour` | TESTED |
| Armour | defence value + 2 x upgrade value of body, helmet, boots and shield | no public source | `S/World/Entities/PlayerEntity.cs:2441` | `CommandTests` | TESTED |
| Defence follows level and VIT | at once | no public source | worked out again when the level or VIT differs from the last time; `S/World/Entities/PlayerEntity.cs:2444`, `:3621` | `CommandTests.TheDefence_FollowsALevelUp_AVitalityPoint_AndAPointTakenBackAsync`, `E2E/PlayerUtils/LevelUpPointsTests` | TESTED |
| Riding: armour part at least the horse's armour | body, head, feet and shield together count at least the horse's armour (32 at level 1, 37 at 10, 41 at 11, 46 at 20, 50 at 21, 59 at 30), 20 more for a named horse, the worn bonuses after; the levels between are in a straight line | no public source | `S/HorseRules.cs` (`Armour`), `S/World/Entities/PlayerEntity.cs` (`CalculateDefence`) | `HorseRulesTests`, `HorseStateTests` | TESTED |
| Riding: the horse's four stats by level | STR, DEX, VIT and INT of each of the 30 levels; each counts only above the rider's own points, the worn bonuses are added after; the maximum HP and SP do not rise | [horse] | the same table (level 30 is the classic row, no public page: the wiki's row is a later one; levels 22 to 30 cannot be reached yet, see that row); `S/HorseRules.cs` | `HorseRulesTests.Stats_AsTheTable`, `AttackSpeedTests` | PROVEN |
| Hit rate (multiplies the damage) | (A + 210) / 300 - 0.3 (2E + 5) / (E + 95), with A and E up to 90 from DEX and the ATTACKER's level | no public source | `S/World/Entities/Entity.cs:393` | CP `HitRate` | TESTED |
| Weapon roll and weapon upgrade bonus | both count twice; the hit rate does not reduce the upgrade bonus | no public source | `S/World/Entities/Entity.cs:435` | `AttackGradeTests`, `NormalHitTests` | TESTED |
| Critical hit | double damage, the percent as it is | [bonuses], [pierce] | `S/World/Entities/Entity.cs:857` | `NormalHitTests.Critical_OnNormalHits_IsTheRawPercentage` | PROVEN |
| Critical and pierce of a skill | from 10 %: 5 + (p - 10) / 4; below: half | no public source | `S/World/Entities/Entity.cs:590` | `SkillDamageTests.SoftCap_HalvesThenQuarters` | TESTED |
| Piercing hit | the target's defence is added back | [pierce] | `S/World/Entities/Entity.cs:880` | `NormalHitTests.Penetration_OnNormalHits_FallsWithTheVictimsResistance` | PROVEN |
| Block (melee) and dodge (arrows) | the item's percent avoids the hit; skills are not avoided; DEX gives none | [bonuses] | `S/World/Entities/Entity.cs:829` | `DodgeBlockTests` | PROVEN |
| Resistances to critical and pierce | taken off the attacker's chance | [bonuses] | `S/World/Entities/Entity.cs:857` | `NormalHitTests.Critical_LessTheVictimsResistance` | PROVEN |
| Bonus against monster families | only the first family that fits, plus the bonus against monsters | no public source | `S/World/Entities/Entity.cs:622` | `AttackBonusTests` | TESTED |
| Where a weapon resistance applies | normal hit and arrow after the defence, the damage floor and the arrow's distance; a melee skill after its area factor and before its defence; never below 0 | no public source | the same; `docs/design/items/item-bonuses.md`; `S/World/Entities/Entity.cs:465`, `S/World/Entities/PlayerEntity.cs:2377`, `S/Skills/SkillDamage.cs:29` | `WeaponResistTests` | TESTED |
| Damage under 3 (melee and skills) | a draw of 1 to 5 | no public source | `S/World/Entities/Entity.cs:461` | `NormalHitTests` | TESTED |
| A player's arrow | no floor; loses 5 % a metre beyond 5 m plus the range bonus | no public source | `S/World/Entities/PlayerEntity.cs:2331` | `BowTests.ArrowDamage_FallsWithTheDistance_AsTheOriginal` | TESTED |
| Player attack speed at the start | 100 | [aspd] | `src/Libraries/Pallasite.Protocol/PlayerConstants.cs:8` | CP `DefaultAttackSpeed` | PROVEN |
| Highest attack and movement speed | 170 and 200; monsters 250 (public pages disagree) | no public source | `S/World/Entities/Entity.cs:125` | CP `OtherConfirmedNumbers` | TESTED |
| Damage on another empire's map | the attacker does 90 % of everything a player causes (cut down, late in the hit), by the kingdom of the map he stands on, against players and monsters; neutral, dungeon, war and arena maps never count | no public source | the same, `Game:Pvp:ForeignMapDamagePercent`, maps of `Game:Pvp:HomeMaps`; `S/World/Entities/PlayerEntity.Pvp.cs:61`, `S/World/Entities/Entity.cs:922` | `ForeignMapDamageTests`, `E2E/Combat/CombatTests` | TESTED |
| Skills that push | 2 m on every hit that lands, 4 m for the long kind; the main target is stunned 4 s | no public source | `GameOptions` | CP `OtherConfirmedNumbers` | TESTED |
| Push of the last blow of a combo | the client decides; the server takes it within limits | no public source | `S/PacketHandlers/Game/SyncPositionHandler.cs:23` | `SyncPositionRulesTests` | TESTED |
| Stun and slow from a normal hit | stun 2 s (4 s from a player on a monster), slow -30 for 20 s | no public source | stun 2 s (4 s on a monster), slow -30 for 20 s; `S/Extensions/GameOptions.cs:991`, `S/Skills/PlayerSkills.Attack.cs:767` | `HitBonusTests.TheStunAndSlowOfAPlainHit_LastTheClassicsTime_StunTwiceAsLongOnAMonster` | TESTED |
| Immunity to stun and slow | works 9 times in 10; several items with it do not add up | no public source | 9 times in 10, from items and from monsters; the items give one flag, so three of them hold no better than one; `S/World/Entities/Entity.Status.cs:32`, `S/World/Entities/PlayerEntity.Skills.cs:15` | `HitBonusTests.StunAndSlowChance_AreStoppedByTheImmunityOfThePlayerHit`, `.ImmunityToStun_FromSeveralItems_StaysNineInTen` | TESTED |
| Slow in an arena match | no rule | - | the first slow lasts 4 s at most, the second half, the third nothing, in 10 s; `docs/design/combat/arenas.md`; `S/World/Entities/PlayerEntity.cs:5323` | `ArenaSlowTests`, `E2E/Arena/ArenaSlowTests` | DIFFERENT ON PURPOSE |
| HP and SP steal | 1 hit in 10, of the damage after the critical and the piercing and before the percent steps, the percent of the smaller of that and what the victim has; the victim loses it on top of the damage (a monster's spirit is not touched) | no public source | the same, `Game:Battle:StealOneIn` (10); `S/World/Entities/PlayerEntity.HitBonuses.cs:23` | `HitBonusTests` (`TheSteal_IsOfTheDamageAfterTheCritical_AndBeforeThePercentBonuses`, `TheVictimLosesWhatWasStolen_OnTopOfTheDamage`, `TheSpiritSteal_TakesFromAPlayerVictim_NeverBelowZero_AndNothingFromAMonster`, `Steal_WorksOnOneHitInTen`), `HitOrderTests`, `E2E/Combat/CombatTests` | TESTED |
| Life or spirit given back by a skill on a plain hit (Enchanted Blade) | a rule of its own, not the items' steal: 80 % of the plain hits, the skill's percent of the smaller of the damage and the victim's life (also for spirit), rounded down, at the steal's step; the victim loses nothing; plain hits and shots, not blocked or dodged ones | no public source | the same; `Game:Battle:SkillStealChance` (80); `S/World/Entities/PlayerEntity.HitBonuses.cs:48` | `HitBonusTests.ASkillsLifeGivenBack_*`, `HitBonusTests.ASkillsSpiritGivenBack_*`, `HitBonusTests.TheItemsSteal_AndASkillsGiveBack_*`, `E2E/Skills/SkillBonusWordsTests` | TESTED |
| Poison, stun and slow of the items: when they roll | at a plain hit with damage and at each shot (even for 0), before the block is known; a block does not cancel them; nothing for a hidden or refused victim | no public source | the same, at the top of `Damage`; `S/World/Entities/Entity.cs:827` | `HitBonusTests.StunAndSlow_AreRolledBeforeTheBlock_AndABlockDoesNotCancelThem`, `HitBonusTests.AShotRollsEvenForNoDamage_AndAPlainHitOfNoDamageDoesNot` | TESTED |
| Reflection of a plain melee hit | the share of the damage so far goes back, before the critical | no public source | the same amount, dealt at the end of the hit; `S/World/Entities/Entity.cs:977` | `HitBonusTests.ReflectMelee_TheAttackersCriticalDoesNotDoubleWhatComesBack` | TESTED |
| Reflection of a magic hit (reflect curse) | none | - | a bonus of ours, of the final damage; `S/World/Entities/PlayerEntity.HitBonuses.cs:62` | `HitBonusTests.ReflectCurse_SendsAMagicHitBack_AndNotAPlainOne` | DIFFERENT ON PURPOSE |
| Poison tick and the dark protection | the tick goes through the shield and the 90 % | no public source | the same; `S/World/Entities/Entity.cs:934` | `PoisonTests.ThePoisonTick_GoesThroughTheDarkProtection_LikeAnyHit` | TESTED |
| Item shop attack and defence percents (at most +300 and -200) | taken after the 90 % rule | no public source | not there: the item shop sells looks only (owner's decision) | - | DIFFERENT ON PURPOSE |
| The ruler's blessing of the kingdom (+10 % attacker's, -10 % victim's) | taken after the 90 % rule | no public source | not there: left out (our choice) | - | DIFFERENT ON PURPOSE |
| Poison | never kills | no public source | a last tick leaves 1 life, burning still kills; `S/World/Entities/Entity.Status.cs:194` | `PoisonTests` | TESTED |
| Poison on a monster | once in its life; less likely on a higher level | no public source | `S/World/Entities/Entity.Status.cs:106` | `SkillDamageTests` | TESTED |
| A monster's plain hit: slow, poison, stun, critical, piercing | each kind of monster has its own chances; how a value counts is not said anywhere public | no public source | the value of the monster table is the percent of the plain hits that land (melee, arrow, bolt; not its skills), scaled by `Game:Battle:MonsterEffectChancePercent` (100); the effects, resistances, immunities and lengths are those of a player's hit, and after a monster's stun no monster stuns that player for `Game:Battle:MonsterStunRestSeconds` (3; a protection of ours, on by default, so that a group of monsters cannot hold a player for ever); our choice, no public source; `S/World/Entities/MonsterEntity.HitEffects.cs` | `MonsterHitEffectsTests`, `E2E/Monsters/MonsterHitEffectsTests` | TESTED |
| Poison from a monster | 10 ticks of 5 % of the maximum, never kills, none from a monster 8 or more levels below the player | [status-effects] | the same; `S/Skills/PlayerSkills.Attack.cs` (`Afflict`), `S/World/Entities/Entity.Status.cs` | `MonsterHitEffectsTests.PoisonOfAMonster_IsTenTicksOfFivePercent_AndNoneEightLevelsAbove`, `.ThePoisonOfAMonster_NeverKills` | PROVEN |
| Monsters that call helpers (summon number) | a few monsters call others while they fight | no public source | while in a fight, 25 % to call one, under 3 of the kind in the group, within 3 m; a thought a second, a limit per fight, nothing after the first 3 for each life of the caller, and leaving with the caller are our choice; `S/World/Entities/MonsterEntity.Helpers.cs` | `MonsterHelperTests`, `E2E/Monsters/MonsterHelperTests` | TESTED |
| Hitting a monster with SP drain | each hit a player lands costs him SP | no public source | the table's value in SP for each hit, plain or skill, down to none; `S/World/Entities/MonsterEntity.HitEffects.cs` | `MonsterHitEffectsTests`, `E2E/Monsters/MonsterHitEffectsTests` | TESTED |
| SP drain by the monster's own plain hit | off by default; the drain is what hitting the monster costs | no public source | off: `Game:Battle:MonsterSpDrainPercent` 0; above 0 it takes that percent of the damage, with the chance of the table; our choice | `MonsterHitEffectsTests.SpiritDrain_TakesItsShareOfTheDamage` | TESTED |
| Monsters short of life, and the death blow | some monsters turn berserk, hard-skinned or much faster when short of life, and some have a blow four times as strong | no public source | under the table's share of life (with flag and value): damage multiplier doubled, hits on it halved, attack speed 250; death blow by the table's chance then one in four, never on a warrior; our choice; `docs/design/monsters/monster-states.md` | `MonsterStatesTests`, `E2E/Monsters/MonsterStatesTests` | TESTED |
| A monster that stands again as another (resurrection number) | the other appears at once; the first gives experience and the quest kill, no yang or items | no public source | as described, for a death by a player; `S/World/Entities/MonsterEntity.Rebirth.cs` | `MonsterRebirthTests`, `DungeonPhaseTests`, `E2E/Monsters/MonsterRebirthTests` | TESTED |
| A reviver brings a companion back | once, full life; the second death gives nothing | no public source | body lies 2 or 3 s, each living reviver draws; `S/World/Entities/MonsterEntity.Rebirth.cs` | `MonsterRebirthTests`, `E2E/Monsters/MonsterRebirthTests` | TESTED |
| A monster's curse | the public page on status changes lists slow, poison, bleeding, stun and burning, and no curse | [status-effects] | no effect, no public page describes one; the value of the table is read and does nothing | - | UNKNOWN |
| Guild war revival with full HP and SP | 50 HP after a death; full only on war maps | no public source | `S/World/RestartRule.cs:13` | `GuildWarTests` | DIFFERENT ON PURPOSE |
| Two arrows of a double shot | each a hit of its own | - | share one hit (owner's decision); `S/World/Entities/Entity.cs:881` | `SkillHitsInTimeTests` | DIFFERENT ON PURPOSE |
| No cap on combat bonuses | - | - | no cap; `docs/project/BACKLOG.md` "Decisions" (owner) | `AttackBonusTests` | DIFFERENT ON PURPOSE |

## 3. Skills

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Group of skills chosen | at level 5 | [training] | `S/Skills/PlayerSkills.cs:46` | CP `WhenSkillsStartAndBecomeMaster` | PROVEN |
| Master (M1) | between 17 and 20 points, certain at 20 | [master] (player guides) | `S/Skills/PlayerSkills.cs:387` | CP `WhenSkillsStartAndBecomeMaster` | PROVEN |
| Chance at 17, 18, 19 | 1 in 4, 1 in 3, 1 in 2 | no public source | `S/Skills/PlayerSkills.cs:387` | `CommandTests.SkillUp_TheChanceToBecomeMaster_IsOneInFourThreeTwo_ThenCertain` | TESTED |
| Books from M1 to G1 | 55 successful reads: 1 at M1, one more each step, 10 at M10 | [book] | `S/Skills/PlayerSkills.cs:282` | CP `FiftyFiveBooksFromM1ToG1` | PROVEN |
| A book costs | 20,000 experience | [book] | `GameOptions` | CP `SkillBooks_CostAndWait` | PROVEN |
| Wait between books | 18 to 30 hours (another page: about 24) | [books-sg] | `GameOptions` | CP `SkillBooks_CostAndWait` | PROVEN |
| Chance of a book | 35 %, certain with the bonus item | no public source | `S/Skills/PlayerSkills.cs:953` | `CommandTests.LearnSkillByBook_ReadsAboveSixtyFive_AndAlwaysCostsTheExperience` | TESTED |
| Leadership books | one book a grade (to M1, M1 to G1, G1 to P); good reads for a level: 1 up to 20, then 1 to 10 (55) and 11 to 20 (155); a failed read keeps the count | [leadership], [fuehrung] | as skill books (wait and its scroll, chance and its scroll, experience, the book used up); refused before anything is spent: no skill path, last level, wrong grade, transformed; `S/Skills/PlayerSkills.cs` | `E2E/Skills/SupportBookTests` | PROVEN |
| Combo books | two levels, from player level 30 and 50, any of the three books, one good read a level | [combo] | chance from the item table (the book's first value, percent; 35 if none); the server counts swings by time, and takes the faster of the first three blows and the chain of the level (our choice of the chains to measure); `S/World/Entities/ComboSpeeds.cs` | `E2E/Skills/SupportBookTests`, `HitBudgetTests` | PROVEN |
| Combo switch | using the skill switches the longer chain on and off; off again after a map change or a new login | [combo-de] | the page tells the activation and how long it lasts; that a second use switches it off, with no cost and no wait, is our choice; the client is told by the command `combo 1` / `combo 0`; a jump inside a map keeps it; a second switch within 0.3 s is dropped, with no word (ours); `S/Skills/PlayerSkills.cs` | `E2E/Combat/ComboSwitchTests`, `HitBudgetTests` | PROVEN |
| Soul stones: alignment cost | 1,000 at G1, +500 each step to 5,500; double when negative; a failure takes a third to a half | [soul] | `S/Skills/GrandMasterTraining.cs` | `GrandMasterReadTests`, `E2E/Items/GrandMasterTests` (G1) | PROVEN |
| Soul stones: chance by grade | 1 in 3, 3, 5, 5, 7, 7, 10, 10, 10, 20; not before 1, 1, 1, 2, 2, 3, 3, 4, 5, 6 readings; certain after 5, 7, 9, 11, 13, 15, 20, 25, 30, 35 | no public source | `S/Skills/PlayerSkills.cs:988` | `GrandMasterReadTests` | TESTED |
| Soul stones: wait | 8 to 12 hours | [soul] | `S/Skills/PlayerSkills.cs:1037` | `GrandMasterReadTests` | PROVEN |
| Fear | plain hits and arrows on the holder do 2, 15, 24 and 37 % less at level 1, M1, G1 and P, and arrows miss by as much; skills are not touched; aggressive monsters of his level or lower leave him alone | [fear] | the same, times the skill power factor (1 % at level 1); which bit of a monster's immunity flags is terror has no public source; `Game:Battle:FearPercent`; `docs/design/combat/berserk-fear.md` | `StanceRulesTests.FearBySkillLevel`, `AggressiveMonsterTests`, `E2E/Skills/StanceSkillTests` | PROVEN |
| Berserk: damage received | plain hits and arrows on the user do about 1, 10, 20 and 30 % more at level 1, M1, G1 and P | [berserk] | 25 % times the skill power factor: 1, 12, 20 and 31 %; `Game:Battle:BerserkDamageTakenPercent` | `StanceRulesTests.BerserkBySkillLevel`, `E2E/Skills/StanceSkillTests` | PROVEN |
| Blessing | less physical damage taken | [blessing] | the row's `RESIST_NORMAL`, on plain hits and shots, once | `E2E/Skills/StanceSkillTests` | TESTED |
| Skill power by level | a class skill's constant at each level: 0.05 at 1, 0.50 at M1, 0.82 at G1, 1.25 at P | [skillpower] | the same value at every level, level 0 being 0; `S/Skills/SkillFormula.cs` | `SkillFormulaTests.ClassSkillKFollowsPowerTable` | CONFIRMED |
| Magic attack and magic defence of a player | 2 x level + 2 x INT; level + (3 INT + VIT) / 3 + half the armour; shown in the character window, not used in the damage | no public source | worked out for the window, no damage reads them; `S/World/Entities/PlayerEntity.cs` | `EquipmentBonusTests` | TESTED |
| Cost, cooldown, duration and strength of each skill | tables of today's game, at level 105 | [aura] | from the operator's data files | `SkillFormulaTests`, `CommandTests` | TESTED |

## 4. Regeneration and potions

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Natural HP regeneration | every 3 s, 15 + 5 % after 3 s without moving, hitting or being hit, else 15 + 1 %; combat never stops it | no public source | the same: 5 % resting, 1 % moving, attacking or hit, and damage never pauses it; `S/PlayerUtils/NaturalRecovery.cs:34`, `S/World/Entities/PlayerEntity.cs` (the tick) | `NaturalRecoveryTests`, `E2E/PlayerUtils/BonusRegenTests`, `BonusRegenTests` (the item bonus) | TESTED |
| Natural SP regeneration | its own amounts, by kind of class and by resting, moving or attacked (for example 10 + 3 % for a resting shaman) | no public source | the same table by kind of class and by state; the magic path is a shaman and a sura of the second skill group; `S/PlayerUtils/NaturalRecovery.cs:40` | `NaturalRecoveryTests` | TESTED |
| Poison and regeneration | poison stops it | no public source | it stops, and so does a stun; the clock goes on | `NaturalRecoveryTests.Poison_StopsTheRecovery_OfTheLifeAndTheSpirit` | TESTED |
| Red potions | 300, 800, 1,200 HP | [potion] | from the item data | `PotionRulesTests`, `E2E/PlayerUtils/PotionTests` | TESTED |
| How fast a potion gives back | each second at most 7 % of the maximum, HP and SP; what does not fit is lost | no public source | `S/PlayerUtils/Potions.cs:9` | CP `OtherConfirmedNumbers`, `PotionRulesTests` | TESTED |
| The glow of a potion | red for life and blue for spirit given back at once, seen by those near; none for a slow potion or one that gave nothing; a speed potion shows the lasting mark of its affect; a fed horse glows red | no public source | the same; `ItemUseHandler.DrinkAsync`, `PlayerEntity.FeedHorseAsync` | `E2E/Content/SmallAnswersTests` | TESTED |
| Red potions on the first login | the first apprentice chest holds 20 small ones, beside other things | [apprentice] | the same count (27001), in the shipped kit that comes with the character, `Game:NewCharacter:Items`; the chest is not built | `NewCharacterOptionsTests`, `E2E/PlayerUtils/ClassicBasicsTests` | CONFIRMED |
| Those potions cannot be traded | not tradeable | [potion] | bound with the character (`Bound` on the row and in the kit): no trade, drop, sale, storage, shop or market; a bound stack never joins another | `E2E/PlayerUtils/ClassicBasicsTests` | TESTED |
| Monster regeneration | from the first damage, every few seconds, during the fight too | no public source | only out of combat (owner's decision), and off by default; `docs/design/monsters/monster-regeneration.md`; `GameOptions` | `MonsterRegenTests` | DIFFERENT ON PURPOSE |

## 5. Experience

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Monster at or below the player | 100 % down to -1, then 98, 96, 94, 92, 90, 85, 80, 70, 50, 30, 20, 10, 5, 1 % at -15 | [exp] | `src/Libraries/Core/Core/Constants/ExperienceConstants.cs:14` | CP `ExperienceOfAMonsterAtOrBelowThePlayer` | PROVEN |
| Monster above the player | +2 % a level to 130 % | [exp] | +5 % a level to 180 %; `docs/design/characters/game-loop-and-balance.md` 2.4 | `ExpRulesTests` | DIFFERENT ON PURPOSE |
| Most one kill gives | a tenth of the level (a wiki of today's game says 20 %) | no public source | `S/PartyExperience.cs:54`; `docs/design/characters/exp-rules.md` | CP `OtherConfirmedNumbers`, `ExpRulesTests` | TESTED |
| Experience needed a level | 300 at level 1, then its own table | [exp-fr] | our own curve (owner's decision); `docs/design/characters/game-loop-and-balance.md` 2.6 | `ExperienceCurveTests` | DIFFERENT ON PURPOSE |
| Highest level | 120 today | [exp] | 99 (owner's decision, same page) | - | DIFFERENT ON PURPOSE |
| Server rate | x1 on official servers | - | x1 by default; the launch rates are the owner's; `GameOptions` | `RatesOptionsTests` | TESTED |
| Party bonus for 2 to 8 | 12, 18, 26, 40, 53, 70, 100 % | [exp], [party] | `GameOptions` | `PartyExperienceTests.TheDefaultBonus_IsTheWikisBySharingMembers` | PROVEN |
| Party together for 60 minutes | +5 %, once, kept until the party ends, added to the bonus of the members; needs 2 near | no public source | the same; `Game:Rates:PartyTimeBonusMinutes` and `PartyTimeBonusPercent`, `S/Extensions/GameOptions.cs` | CP `PartyTimeBonus` | TESTED |
| Party split | equal, or in proportion to the levels | [party] | `S/PartyExperience.cs` | `PartyExperienceTests.ByLevel_ShareInProportionToLevel_EachWithItsOwnLevelFactor` | PROVEN |
| Range to share and to count an attacker | 50 m from the monster | no public source | `S/PartyExperience.cs:12` | CP `OtherConfirmedNumbers`, `E2E/Party/PartyExperienceTests` | TESTED |
| A member who does nothing gets nothing | not in the classic game | - | 120 s of taking part; `docs/design/social/party-taking-part.md` | `PartyTakingPartTests` | DIFFERENT ON PURPOSE |
| Several attackers: experience | the one with the most damage (a party counts as one, its members' damage added) first gets 20 %, the rest is split by damage | no public source | `S/DamageSplit.cs` (`Experience`), `S/World/Entities/MonsterEntity.cs` (`GiveSplitExperience`) | `ClassicRewardTests`, `DamageSplitTests` | TESTED |
| A monster called by a metin stone | the players get half of its experience; the other half is added to the stone's own, shared out by the usual rules when the stone breaks (and lost with it when it does not); a stone with no experience gets nothing; a dungeon's copy keeps its own rules | no public source | `S/World/Entities/MonsterEntity.cs` (`ExperienceForPlayers`, `CalledBy`), `S/World/AI/StoneBehaviour.cs` | `ClassicRewardTests.AMonsterCalledByAStone_GivesHalfToThePlayers_AndHalfToTheStoneThatPaysItWhenItBreaks` | TESTED |

## 6. Drops and yang

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Drop chance by level difference, normal and boss | normal: the experience list at or below, +5 a level above up to 180; bosses 1, 3, 5, 7, 15, 30, 60, 90 to 99, 100, then +5 to 180; rare 10 and 5 point jumps | no public source | `GameOptions` | `EconomyDropsTests.DropPercentages_WithoutConfiguredTables_AreTheOriginal` | TESTED |
| Chance of yang by monster rank | 20, 20, 25, 30, 50, 100 %, by the same level list | no public source | `S/Services/DropProvider.cs:347` | `EconomyDropsTests.GoldDropPercent_LikeTheOriginal` | TESTED |
| Bursts of yang | 1 kill in 100: 10 piles; a boss: 25 to 35 piles; rare x10 and x5 | no public source | `S/Services/DropProvider.cs:375` | `EconomyDropsTests`, `E2E/Drops/MonsterGoldTests` | TESTED |
| Who owns the items | one item: the biggest damager (one character, never a party's sum); two or more: in turn, from the last made, to those with at least 10 % of the damage, highest first, and a party's turn goes round its members within 30 m; nobody with a tenth: no owner; yang has none. In the owner's time only he takes it up, or a member of his own party, who hands it to him (alive on the map, within 50 m of the item, with room; else the usual refusal); a stranger, in a party or not, is refused (`PlayerEntity.OwnerInMyParty`) | no public source | `S/World/Entities/MonsterEntity.cs` (`CalculateDrops`, `ItemTurnOrder`, `PartyTurn`), `S/DamageSplit.cs` | `ClassicRewardTests` | TESTED |
| Only the owner may pick up | 30 s | no public source | `GameOptions` | CP `OtherConfirmedNumbers` | TESTED |
| Time on the ground | items and monster yang 5 min, yang a player drops 150 s | no public source | `S/World/Entities/GroundItem.cs:17` | CP `OtherConfirmedNumbers` (the 5 min) | TESTED |
| Yang picked up is told | the amount gained, to who gained it (in a party, each his own part) | no public source | one message with the amount and the new total, also with the third hand; `S/World/Entities/PlayerEntity.cs` (`PickupAsync`) | `E2E/Content/SmallAnswersTests` | TESTED |
| Yang picked up in a party | equal parts for the members near, what is left to the one who picks up | no public source | the members who share the experience of a kill, within 50 m of the one who picks up; each part written alone; also with the third hand; `docs/design/social/party-yang.md`, `S/World/Entities/PlayerEntity.YangShare.cs` | `ItemDropPersistenceTests.PartyYang`, `E2E/Party/PartyYangTests` | TESTED |
| More drops with a positive rank | +1 % to +5 % | [rank] | +1, +2, +3, +5 % of the chance for the four positive ranks, nothing for the others; the rank of the one who owns the kill; joins the mall bonus; `Game:Drops:RankBonus` turns it off; `S/AlignmentRules.cs` (`DropBonusPercent`) | `EconomyDropsTests` (`TheRankBonus_*`), E2E `AlignmentTests` | TESTED |

## 7. Upgrading and item bonuses

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Failure at the blacksmith | the item is destroyed | [upgrade] | `S/PlayerUtils/ItemRefinement.cs:78` | CP `AFailedUpgrade`, `ItemRefinementTests` | PROVEN |
| Failure with a blessing scroll | one level down | [upgrade] | `S/PlayerUtils/ItemRefinement.cs:78` | CP `AFailedUpgrade` | PROVEN |
| A scroll that raises the smith's chance | the Dragon Scroll: 10 % more than the smith, a failure takes one grade and does not destroy; the Blacksmith's Handbook more, no number | [dragon] | the kind `table N` of `refine_scrolls.txt` (the step's chance plus N points, at most 100; the server ships no scrolls file); `S/PlayerUtils/ItemRefinement.cs` | `RefineTablesTests`, `E2E/Items/ItemTests` | TESTED |
| A scroll that keeps the level on failure | the magic stone: on a failure the item is neither destroyed nor lowered | [magic-stone] | the kind `stone` of `refine_scrolls.txt`: the table's chance, the item stays, the stone, materials and yang are spent; its own movement reason (`UpgradeKept`); `S/PlayerUtils/RefineTables.cs`, `S/PlayerUtils/ItemRefinement.cs` | `CP` `AMagicStoneKeepsTheItem`, `ItemRefinementTests.Confirm_MagicStone_FailureKeepsTheItem_EverythingSpentOnce`, `E2E/Items/ItemTests.Refine_WithAMagicStone_AFailureKeepsTheItemAsync` | PROVEN |
| Chances and materials of each step | the exact chances are not known | [upgrade], [smith] | from the operator's data files; `S/PlayerUtils/ItemRefinement.cs:54` | `RefineTablesTests` | not public |
| Adding and changing bonuses, their values | not gathered | - | `docs/design/items/item-bonuses.md` | `ItemBonusTests`, `ItemAttributeDesignTablesTests` | TESTED |
| Percent bonus to maximum HP and SP | adds at most 3,500 HP and 800 SP | no public source | `S/World/Entities/PlayerEntity.cs:579` | `EquipmentBonusTests` | TESTED |
| Sash absorption | 25 % today | - | 20 % (owner's decision); `docs/design/characters/game-loop-and-balance.md` | `SashCapTests` | DIFFERENT ON PURPOSE |

## 8. Items and inventory

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Bag | 4 pages of 45; the first two are free, the third and fourth are opened with an item | [inventory] | 4 pages, all open: our choice (27 Dec 2026), as the client shows four and characters keep items on the third and fourth, which closing would lock away; the item that opens pages can come later as an option; `S/PlayerUtils/Inventory.cs:16` | `E2E/Items/ItemTests` | DIFFERENT ON PURPOSE |
| Largest stack | 200 | no public source | `S/PlayerUtils/Inventory.cs:426` | CP `OtherConfirmedNumbers` | TESTED |
| Quick bar: a shortcut to an item | it follows the item in the bag and goes away when the item leaves it; a potion or timed booster used up or stacked away passes it to the next pile of the same item; a weapon put on in place of a worn one leaves it on the cell, with the one taken off; a refined piece keeps it | no public source | on one refined or partly dropped it stays: our choice; `S/PlayerUtils/QuickSlotBar.cs` (`Reconcile`), `S/World/Entities/PlayerEntity.cs` (`ShortcutsGoOn`) | `E2E/Items/QuickBarTests` | TESTED |
| Most yang held | 1,999,999,999 | [shop] | `S/YangLimit.cs:12` | CP `YangAndShopLimits`, `YangLimitTests` | PROVEN |
| Selling to a merchant | a fifth of the price, less 3 % | no public source | `S/World/Shop.cs:247` | `ItemDropPersistenceTests` (`SellPrice`) | TESTED |
| Level, class and gender to wear | from the item data | - | from the item data | `CommandTests` | TESTED |
| Belt and its slot | today's game | - | worn, with a bag of its own, with `Game:Belts:Enabled`, off by default (`docs/design/items/belts.md`) | `ItemDropPersistenceTests`, `E2E/Items/BeltTests` | DIFFERENT ON PURPOSE |
| The two special places | slots 7 and 8, equal: the first if it is empty, otherwise the second; a third item swaps with the second; only the special type with the special mark is worn | no public source | `S/PlayerUtils/Equipment.cs`, `S/World/Entities/PlayerEntity.Special.cs` | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Two special items that exclude each other | the same item twice, or two of one kind, is refused with a message | no public source | the same; the kinds are lists in `Game:Special:Kinds` (none by default) | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Putting on a special item | refused within 1.5 s of the own last attack or skill, and while transformed; taking off is allowed | no public source | the same (`Game:Special:PutOnAfterAttackMs`) | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Grilled Sweetfish and Goldfish | +10 % and +50 % experience for 30 minutes, one fish at a time | [fishing], [goldfish] | the same; beside the 30-minute ring or potion, added to it; `docs/design/items/experience-fish.md` | `E2E/Fishing/ExperienceFishTests` | CONFIRMED |
| Timed experience bonuses together | +100 % at most (no public source); one that alone gives more keeps its own (our choice: [combination] lists a +150 % potion) | no public source | `Game:Rates:TimedExpBonusCap`; worn items are not counted; `docs/design/items/experience-fish.md` | `E2E/Fishing/ExperienceFishTests` | TESTED |
| Skill Reset Document (71003, 39009) | one chosen skill is forgotten, at most 17 points come back, book levels are lost; any rank; the next Master at 17 is certain after it and not after the paid reset | [reset], [resetpt], [resetde], [oldlady] | the same, in a window with two questions; class skills that points raise only, no lowest level, no wait, the Master goes to the first skill at 17, once (no public source); `S/World/Entities/PlayerEntity.SkillReset.cs`, `docs/design/items/skill-reset-document.md` | `E2E/Skills/SkillResetDocumentTests` | CONFIRMED |
| Bravery Cape (70038, 39006, 70057, 76007) | pulls the idle monsters around; bosses come, metin stones and those already fighting do not; one spent for each use, no wait; not in a safe zone | no public source | the same, within 50 m and each with 80 %; `S/World/Entities/PlayerEntity.BraveryCape.cs`, `docs/design/items/bravery-cape.md` | `E2E/Items/BraveryCapeTests` | TESTED |
| Hair dyes: the wait and the end of a dye | a dye again only 3 levels later; a dye ends with the bleach or when a hair style is put on | [dye] | the same; `S/World/Entities/PlayerEntity.HairDye.cs`, `docs/design/items/hair-dye.md` | `E2E/Items/HairDyeTests` | CONFIRMED |
| Hair dyes (70201 to 70206): the rest | one spent for each use, no lowest level; the bleach ends the wait; refused with a hair style worn | no public source | the same | `E2E/Items/HairDyeTests` | TESTED |
| Time of special items | wearing minutes count only worn and in the game; real-time ones count always; the item goes at 0 | no public source | the same, with a line to the player five minutes before and when it ends (not in the classic game) | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Experience bonuses of worn items | each bonus on the result of the last: 50 % and 20 % make x1.8 | no public source | `S/SpecialItemEffects.cs`, `PlayerEntity.ScaleExperience`; effect `Experience` of a kind in `Game:Special:Kinds` | `SpecialEffectsTests`, `E2E/Items/SpecialEffectsTests` | TESTED |
| Chance of items doubled | once, whether from a bought status, the gloves or both | no public source | `S/Services/DropProvider.cs`, effect `DropChance` (the chance times 2 once, in every list that reads it; the range of the roll does not change, no public source for it; the list with a minimum player level has a fixed chance; the old +50 / +100 range bonus is gone) | `EconomyDropsTests.TheDoubleDropChance_IsOnce_WhateverGivesIt` | TESTED |
| Lucky coin | doubles the chance of yang, up to 100 %, not the amount | no public source | `S/Services/DropProvider.cs`, effect `YangChance` | `EconomyDropsTests.TheLuckyCoin_DoublesTheYangChance_UpTo100` | TESTED |
| Leader's book | worn by the leader: +30 points of party experience | no public source | `Entity.LeaderBookPoints`, effect `LeaderBook` (30 is written in the kind) | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Third hand | the yang of a kill goes straight to the purse | no public source | `PlayerEntity.TryTakeYangAtOnce`, effect `ThirdHand`; a purse that cannot take it leaves the pile on the ground | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Wind shoes | +30 movement speed | no public source | effect `MoveSpeed` (30 is written in the kind) | `ItemDropPersistenceTests.SpecialItems` | TESTED |
| Treasure chests and keys | a chest opens with its key, dragged onto it | [goldkey], [silverkey], [goldchest], [silverchest], [goldkeyde] | the two matched by the first value of the item table; `S/PacketHandlers/Game/ItemUseToItemHandler.cs`, `docs/design/items/item-boxes.md` | `E2E/Items/ChestKeyTests` | CONFIRMED |
| Opening a chest: what it costs | one key and one chest are used up, and it never fails | no public source | one unit with the prize; a double-click only asks for the key | `E2E/Items/ChestKeyTests`, `ItemDropPersistenceTests.Boxes` | TESTED |

## 9. Monsters and metin stones

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Aggressive sight | from the monster data; with 0 in the data the monster never attacks first, but fights back | no public source | the same: from the data, 0 sees nobody and the monster fights back when hit; `S/World/AI/SimpleBehaviour.cs:786` | `AggressiveMonsterTests.WithASightOfZero_ItNeverAttacksFirst_ButFightsBack` | TESTED |
| Giving up a chase: distance | target 40 m away: it forgets the target and stays where it is | no public source | `S/World/AI/SimpleBehaviour.cs` (`GIVE_UP_DISTANCE`) | `AggressiveMonsterTests.ATargetFortyMetresAway_IsForgotten_AndItStaysWhereItIs` | TESTED |
| Giving up a chase: time | 15 s without being HIT and more than 50 m from where it was last hit (born, when never hit); one that cannot move: 15 s with the target out of reach; in a group only the leader decides | no public source | `S/World/AI/SimpleBehaviour.cs` (`Update`, `FollowedLeader`) | `AggressiveMonsterTests.GivesUpAfterFifteenSeconds_GoesHome_ThenAttacksWhoIsInSight`, `.ADodgingPlayerNearItsPlace_NeverMakesAMovingMonsterGiveUp`, `.ThatCannotMove_GivesUpAfterFifteenSecondsOutOfReach_AndStays`, `.InAGroup_OnlyTheLeaderGivesUp_TheFollowerGoesToIt` | TESTED |
| Poison keeps a chase alive | the poison of the target counts as a hit | no public source | each tick of poison is damage dealt by the target, so the 15 s without a hit start over; `S/World/Entities/Entity.Status.cs`, `S/World/AI/SimpleBehaviour.cs` (`Hurt`) | `AggressiveMonsterTests.APoisonedMonster_IsNotGivenUpOn_WhileTheTargetsPoisonRuns` | TESTED |
| Stolen life and aggression | the life a steal takes on top is not part of the hit | no public source | the weight of a hit is its damage; the steal is not added; `S/World/Entities/Entity.cs` | `MonsterAggroTests.TheLifeStolenOnTopOfAHit_IsNotCountedForTheAggression` | TESTED |
| After giving up | walks back to where it was last hit, also when the next one who hit it is too far to be taken; when the target was too far it stays; followers more than 10 m away go to the leader | no public source | `S/World/AI/SimpleBehaviour.cs` | `AggressiveMonsterTests.ItWalksBackToWhereItWasLastHit_NotToWhereItWasBorn`, `.ATargetFortyMetresAway_IsForgotten_AndItStaysWhereItIs`, `.GivenUp_WithTheNextAttackerTooFar_ItStillWalksBack` | TESTED |
| Respawn | each place has its own clock that fills what is missing: full at the start, the first turn after its `time` plus 0 to 16 s, then every `time` seconds, not counted from the kill; a group is missing once the body of the leader it came with is gone, whatever the rest does; no limit on the groups left over | no public source | the same, on by default (`Game:Respawn:Classic`): `S/World/Map.cs` (`StartClassicClocks`, `ClassicTurn`), `S/World/MonsterGroup.cs`. As a technical protection a place keeps at most 10 of its largest groups without a leader. Off: a group comes back when all of it is dead | `ClassicRespawnTests` | TESTED |
| Count of a spawn line | so many of the line are alive at the same time: a monster, a whole group, or a group drawn anew for each of a collection; all placed at the start, each at its own spot of the rectangle; a turn of the clock brings back all that are missing; the percent column does nothing; a line with a time of 0 never appears on a map of the world | no public source | the same: with `Game:Respawn:Classic` a turn fills all that are missing, without it each comes back by its own timer; the limit of leaderless monsters is one for the whole line; one that finds no free ground waits for the next turn; a count is kept within 1 to 100 at the load, with a warning; lines with a time of 0 are left out at the load, with one warning for each map that says how many (a copy reads no spawn file); `S/World/Map.cs`, `S/Services/ParserService.cs` | `ClassicRespawnTests`, `E2E/Monsters/SpawnCountTests` | TESTED |
| How long a body stays | not on a public page | no public source | 5 s: our choice; `S/World/Entities/MonsterEntity.cs` (`Update`) | `BodyStaysTests` | not public |
| Pace of blows and reach | about 2 s at speed 100, reach 1.15 x the monster's | no public source | the classic pace as the owner set it; reach 1.15 x for magic only; `GameOptions` | `MobAttackSpeedTests`, `E2E/Monsters/MonsterPaceTests` | DIFFERENT ON PURPOSE |
| A player's melee reach | 3 m, or 1.15 x the reach of a melee monster | no public source | `S/World/Entities/PlayerEntity.cs:2112` | `AttackReachTests` | TESTED |
| Monster skills: when one is used and where it hits | bosses have one or two skills, shown only by their motion | no public source | at an attack within the plain range +15 %, two slots in order, 50 % each, a cooldown each; hits at points ahead fixed at the start; on for the classic bosses; `S/Skills/MonsterSkillCaster.cs` | `MonsterSkillTests`, `E2E/Monsters/MonsterSkillTests` | TESTED |
| Monster skills: radius, cooldown, damage and push | not said | no public source | the numbers of `S/Skills/ClassicRows.cs`; our choice | `MonsterSkillTests.TheClassicRows_AreValid_AndAnOperatorsRowTakesTheirPlace` | TESTED |
| Metin stone calls its groups | 10 waves: 1, 1, 2, 2, 2, 2, up to 3, 3, 3, 3 | [metin] | `S/World/AI/StoneBehaviour.cs:112` | CP `MetinStoneWaves` | PROVEN |
| At which HP each wave | the first at the first real damage (99 %), then at 90, 80 ... 10 %; only the lowest of skipped steps. Checked once a second | no public source | `S/World/AI/StoneBehaviour.cs:90`: the same steps; differs only at exactly 90, 80 ... % (ours waits for the next point of life) and in that it looks at each hit, not once a second. Not changed | `MetinStoneTests` | TESTED |

## 10. Death

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Experience lost | levels 10-27: 4 %, 28-44: 3 %, 45-62: 2 %, 63 and above: 1 % of the level | no public source | the same bands (`Game:Death:Bands`); `docs/design/characters/game-loop-and-balance.md` 2.5 | `DeathLossTests` | TESTED |
| Most lost | 800,000 | [exp] | `GameOptions` | CP `ADeathTakesAShare_AtMost800000` | PROVEN |
| Nothing lost in town or to a player | yes | [exp] | `S/World/Entities/PlayerEntity.cs:1244` | `DeathLossTests.WhatTheRuleSpares_LosesNothingAsync` | PROVEN |
| Chance of losing, lowest level | 1 death in 3, from level 10 | no public source | `GameOptions` | `DeathLossTests` | TESTED |
| Reviving in town, HP, protection | 7 s; 50 HP; 5 s of protection after "here", ended by the first attack | no public source | `GameOptions` | CP `OtherConfirmedNumbers`, `RestartRulesTests` | TESTED |
| Wait before reviving here | 10 s | [hitpoints] | the same; `GameOptions` | `RestartRulesTests` | CONFIRMED |
| Logging out while dead | not on a public page | no public source | settles the death as reviving here (the same chance of losing experience, taken at the logout, once), alive where he fell at the next login with 50 HP (a war's full life) and the protection after reviving; a copy, or a death that allows no reviving here, keeps its own return; `S/World/Entities/PlayerEntity.DeadLogout.cs` | `E2E/Combat/DeadLogoutTests` | TESTED |
| The wait of a death over a relog | not on a public page | our choice | what is left of the wait is served after the relog, then he is stood up where he fell; `S/World/Entities/PlayerEntity.DeadLogout.cs` | `E2E/Combat/DeadLogoutTests` | TESTED |
| Protection on entering the game | 5 s | no public source | after "here" and on entering (`Restart:EntryProtectSeconds`) | `E2E/PlayerUtils/ClassicBasicsTests` | TESTED |
| Reviving by itself | in town after 180 s | no public source | 180 s, then the town by the same path as the choice; not in a copy, a match, a round or after a death a war decided; `S/Extensions/GameOptions.cs` (`AutoTownSeconds`) | `RestartRulesTests`, `E2E/PlayerUtils/ClassicBasicsTests` | TESTED |
| The effect or item that avoids or halves the loss | an effect avoids it, a worn item halves it | [exp] | an effect avoids it; `Game:Death:HalfLossItems` lists the items (empty: the Goddess Tear, 70012) that halve it when worn in a special place, after the cap, not used up; `S/World/Entities/PlayerEntity.cs` (`SettleDeathLoss`) | `DeathLossTests`, `E2E/Combat/DeathLossTests` | TESTED |
| Items dropped by a negative rank | from level 50; 20 to 80 % by rank, up to 40 items and 4 worn | [rank] | the numbers of the wiki; from which killer: any but a duel, a war or a match (the wiki does not say); `Game:Death:Items`; `S/World/Entities/PlayerEntity.DeathItems.cs` | `DeathItemsTests`, `ItemDropPersistenceTests.DeathItems`, `E2E/Items/DeathItemsTests` | TESTED |

## 11. Alignment and PvP

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Time online outside safe zones | 1 point in 2 minutes; 6 a minute while negative | [rank] | `S/AlignmentRules.cs:62` | CP `AlignmentByTimeOnline`, `AlignmentTests` | PROVEN |
| Zen Bean | 500 rank points back while the rank is negative, never past zero | [zen], [rank] | item `Game:ZenBeanItem` (70102); with no negative rank it is kept | `E2E/Combat/AlignmentTests` | PROVEN |
| Murder of one's own kingdom | 2,000, shared by the group | [rank], [party] | `S/AlignmentRules.cs:14` | CP `AlignmentOfAMurder`, `AlignmentTests` | PROVEN |
| Alignment from monsters | at most 10 levels below; +0.2, or +0.7 while negative (a wiki says 9 and more for higher ones) | no public source | `S/AlignmentRules.cs:29` | `AlignmentTests.MonsterKill_ByTheLevelDifferenceAndTheAlignment` | TESTED |
| Who gets it | the biggest damager, one character, not his party | no public source | `S/World/Entities/Entity.cs` (`Damage`, `aligned`), `S/World/Entities/MonsterEntity.cs` (`DropOwner`) | `ClassicRewardTests.TheAlignmentOfAKill_IsTheBiggestDamagersAlone_NotTheKillers`, `.TheAlignment_IsNotSharedWithTheBiggestsParty` | TESTED |
| Protection of the low levels | below level 15, on the maps of one's own empire | no public source | below level 15 (`Game:Pvp:ProtectBelowLevel`) | `PvpModeTests` | TESTED |
| Killer mark | 30 s from the first attack, not renewed, gone at death | no public source | `GameOptions` | CP `OtherConfirmedNumbers`, `PvpModeTests` | TESTED |
| A challenge nobody answers | stays 10 minutes, as a duel does | no public source | lapses after 10 minutes, one waiting for each pair; `docs/design/combat/pvp-duels.md` | `PvpManagerTests` | TESTED |

## 12. Party

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Asking to join a party | the question goes to the leader, also when a member was asked; same kingdom, at most 30 levels from the leader and at most 8 members; 10 s to answer, one open question for each player; the box "refuse party requests" refuses without a reason; refused from inside a dungeon or a match and to a leader in a dungeon or hidden from the asker; a player in a party carries the group state bit, which is where the client offers the question | [party] for the levels and the size, else no public source | at most 3 wait for one leader, and 30 s before asking the same leader again after a no: our choice; `S/PartyRequests.cs` | `E2E/Party/PartyRequestTests` | TESTED |
| Members, level gap to the leader | 8, 30 levels | [party] | `S/PartyRules.cs:25` | CP `GuildAndPartyLimits`, `PartyGuildHandlerTests` | PROVEN |
| The leader leaves, or only two are left | the party ends; logging out keeps the member | no public source | `S/PartyManager.cs:67` | `PartyGuildHandlerTests`, `E2E/Party/PartyTests` | TESTED |
| Leaving, removing and ending a party inside a dungeon | refused when the one who asks is inside | no public source | refused when the one who asks or the member concerned is inside (an ending: anybody in the game); a text says so; `S/PacketHandlers/Game/Party/PartyLeaveHandler.cs` | `E2E/Party/PartyCallTests` | DIFFERENT ON PURPOSE |
| Roles given by the leader | six (attacker, blade fighter, blocker, skill master, berserker, defender), opened by the leader's Leadership, one role a member, none for the leader; the bonus needs the member near (5,000 units, or the same dungeon), looked at again every 3 s; a role stays when the member is far or the leader away; the blocker adds seconds to good and bad effects alike | no public source | the same, except the blocker: its seconds go only to the good effects the member puts on himself or others, never to a stun, a slow, poison or fire (a stun a minute longer would end a fight); the power is a table of the Leadership's own made from the public numbers of the attacker (levels 5, 10, 20, 30, 40), straight lines between them (`S/PartyRoles.cs`) | `PartyRolesTests`, `PartyRoleBonusTests`, `E2E/Party/PartyRolesTests` | DIFFERENT ON PURPOSE |
| Party chat | to the members, only when near (German and Portuguese chat pages); group chat does not cross channels (German channel page) | German and Portuguese chat pages, German channel page | two pages say near, none gives a distance; ours reaches every member on the channel, on any map: our choice, for a party that spreads out. The speaker is included. The form "Name : text" (also of the normal line, the shout and the guild line): no public source. At most 512 characters; the gates of the other lines; who has no party is told so | `E2E/Guilds/PartyGuildChatTests` | DIFFERENT ON PURPOSE |
| Calling a member to the leader | from Leadership 20, at once, no question | no public source | from Leadership 20, but the member is asked and says yes; a wait between calls (longer after a "no"), and the member may refuse them until he leaves the party; nothing open or pending on either side; same map and channel; not in a dungeon, a war, an arena, a duel, a fight or dead; a place to stand with a free walk to it (`Game:Party`) | `E2E/Party/PartyCallTests` | DIFFERENT ON PURPOSE |

## 13. Guild

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Founding | level 40, 200,000 yang | [guild] | `GameOptions` | CP `GuildAndPartyLimits`, `E2E/Guilds/GuildFoundingTests` | PROVEN |
| Kingdom languages | ordinary lines of another kingdom are not understood; a language skill (books, in full at M1) and the Language Ring lift it | English wiki [Linguistic](https://en-wiki.metin2.gameforge.com/index.php/Linguistic) and [Language Ring](https://en-wiki.metin2.gameforge.com/index.php/Language_Ring); German wiki [Sprachenring](https://de-wiki.metin2.gameforge.com/index.php/Sprachenring) | ordinary lines and whispers; the share of letters left readable by level (10 % at 0, 20 % at 1, to 90 % at 19, all at 20): no public source for the shares, our choice; staff read and are read in full (our choice); `Game:Chat:KingdomLanguages` | `KingdomLanguageTests`, `E2E/Content/KingdomLanguageTests` | TESTED |
| Shout | the shouter's kingdom only, on every map and channel; from level 15, 15 s between two | Gameforge wiki: German "Chat-Fenster" and "Channel", Portuguese "Chat Geral", English "User Interface" | the same reach, level and wait. Two decisions of 28 Dec 2026, with no public source: a line too early is dropped as there, but the shouter is told the seconds left (he loses nothing and learns why); staff read all kingdoms, to be able to moderate them. The line carries the reader's kingdom | `E2E/Chat/ShoutTests`, CP `ChatFloodTests` | DIFFERENT ON PURPOSE |
| Guild chat | every member online, on any map and any channel | German and Portuguese guild pages, German channel page | the same, the speaker included, on every process; "Name : text" (the form: no public source) with no rank, level or kingdom, at most 512 characters, never scrambled; the gates of the other lines; who has no guild is told so | `E2E/Guilds/PartyGuildChatTests` | CONFIRMED |
| Guild money | any member deposits, only the owner withdraws; at most 2,000,000,000 yang, a deposit above it refused whole | no public source; the cap is our choice | `GuildMoneyHandler`, `Game:Guild:MaxMoney` | `E2E/Guilds/GuildMoneyTests` | TESTED |
| Guild smiths | three kinds (weapons; body armour, shields, helmets; the rest worn), the town's window and recipes with a chance "10 % higher" | [guildland]; as ten points: no public source | the upgrade that exists, ten points for everybody; `Lands/GuildSmith.cs`, `buildings.json` | `E2E/Lands/GuildLandTests` | CONFIRMED |
| Guild smith: fee and share | a member 90 %, a stranger of the kingdom 100 %, of another kingdom 300 %; the guild gets 10 % of what a stranger pays | no public source for the classic time ([guild], today's page: 10 % and three times, a 30 % member discount) | the share out of the fee, in the write of the upgrade, cut at the guild's most | `E2E/Lands/GuildLandTests` | TESTED |
| A war needs | 8 members and ranking points on both sides, the other master online; no guild level (a wiki of today's game says level 2) | no public source | `S/GuildWars/GuildWarManager.cs:330` | CP `GuildAndPartyLimits`, `E2E/GuildWars/GuildWarTests` | TESTED |
| Wait after leaving or disbanding | 1 day for both at the start; a wiki of today's game says 7 | [guild] | 1 and 1, each a setting (`Game:Guild:WithdrawDelayDays`, `DisbandDelayDays`); a removed member and a member of a disbanded guild count as one who left, offline or not | `GuildTests` | CONFIRMED |
| Members by guild level | 32 at level 1, then 2 more a level: 50 at level 10, 70 at level 20 | [guild] (its table agrees up to level 18) | the same, from the guild level, for old guilds too; a guild over its limit keeps its members and takes nobody; `GuildConstants.MaxMembers` | `GuildTests`, `E2E/Guilds/GuildMembersTests` | CONFIRMED |
| Guild skills: what each gives | Blood and Benediction 20 %, Holy Armour 10 %, Acceleration 15 % (both speeds), Wrath 50 %, Casting Aid 50 % at level 7, level 1 to 7 evenly, cut down to whole percents | [guild] | `S/GuildSkills.cs` (`Percent`): the numbers the page shows, 20 and 50 at level 7 | `GuildSkillsTests`, `E2E/Guilds/GuildSkillsTests` | PROVEN |
| Guild skills: cost and wait | 171, 192, 214, 235, 257, 278, 300 spirit, the same for all six; 600 s for Blood and Benediction, 480 s for the other four, one wait for the whole guild on every channel | [guild] | `GuildSkills.Cost`, `Game:Guild:SkillWaitSeconds`; the wait is a shared-cache key with its time, so a restart clears it | `GuildSkillsTests`, `E2E/Guilds/GuildSkillsTests` | PROVEN |
| Guild spirit | 400 + 100 a level after the first, a new guild full, a level gained fills it, no recovery by itself; any member refills it, 100 yang a point, from his own purse (a wiki of today's game says the treasury) | [guild] | `GuildSkills.MaxSpirit`; a spirit never saved is full; the refill is one write unit with the yang and refused whole if it no longer fits | `GuildSkillsTests`, `E2E/Guilds/GuildSkillsTests` | CONFIRMED |
| Guild skill points | 1 for each level after the first, only the leader (first rank) gives them, any order, up to 7, no way back, a new leader changes nothing | no public source | `S/GuildManager.cs` (`RaiseSkillAsync`, one conditional update), `S/Commands/Guild/GuildSkillUpCommand.cs` | `GuildSkillsTests`, `E2E/Guilds/GuildSkillsTests` | TESTED |
| Who casts, and when | the leader and the ranks with the right to use skills (a wiki of today's game says anyone), only in a running guild war, on every online member of the guild on that process; a new cast replaces the old effect | no public source | `S/GuildSkillActions.cs` | `E2E/Guilds/GuildSkillsTests` | TESTED |
| How long the effects last | 300 s Blood and Benediction, 180 s the others, plus the blocker's seconds; they end with the war and when the member leaves the guild | no public source | `Game:Guild:SkillSeconds`, `S/World/Entities/PlayerEntity.GuildSkills.cs` | `E2E/Guilds/GuildSkillsTests` | TESTED |
| A cast while riding or transformed | the spirit is spent and nobody gets anything | no public source | refused with a text, nothing is spent; riders still receive the effects, transformed members do not get the speeds | `E2E/Guilds/GuildSkillsTests` | DIFFERENT ON PURPOSE |
| Land and buildings | exist | [guild] | plots from the Land Agent, buildings with the build mode, walls, pulling down, loss of a plot nobody visits, smiths, the alchemist, the altar of power (`Lands/`); not built yet: the emblem | `E2E/Lands/GuildLandTests` | CONFIRMED |

## 14. Trade, shops, storage, market

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| Trade between players | no numbers | - | `docs/design/economy/trades.md` | `E2E/Items/TradeTests` | TESTED |
| Private shop slots | 40 | [shop] | `src/Libraries/Pallasite.Protocol/Packets/Game/PrivateShop/MyShopBuild.cs:14` | CP `YangAndShopLimits` | PROVEN |
| Level to open a shop | none | [shop] | none (`MinLevel` 0); `S/Extensions/GameOptions.cs` | `ItemDropPersistenceTests` (defaults), `E2E/PlayerUtils/ClassicBasicsTests` | CONFIRMED |
| Item needed to open a shop | a bundle (50200), used up at each opening | [shop] | the bundle, one used up in the write unit of the opening, nothing spent when it is refused; `S/Shops/PrivateShop.cs` | `ItemDropPersistenceTests`, `E2E/PlayerUtils/ClassicBasicsTests` | CONFIRMED |
| Prices of the last shop | the silk bundle remembers the prices typed, and suggests them the next time | [silk-bundle] | the silk bundle (71049) offers the price of one piece of at most 40 items, kept with the character, on its first use after each entry; the ordinary bundle offers none; `S/World/Entities/PlayerEntity.ShopPrices.cs` | `ShopPricesTests`, `E2E/Market/ShopBundleTests` | CONFIRMED |
| Where a shop may open | anywhere, with the body armour off | no public source | any map (`SafeZoneOnly` false); body armour off (`BodyArmourOff`); never in a match | `E2E/Market/PrivateShopPlaceTests` | TESTED |
| Worn body armour while opening a shop | off | no public source | must be off (`Game:PrivateShops:BodyArmourOff`); a shop does not open inside a copy of a map or in a guild war, nor near an NPC, a warp or an entrance (`MinDistance`); while it is open nothing in the bag or on the body moves | `E2E/Market/PrivateShopPlaceTests` | TESTED |
| Price limits | no bound items; own yang plus all prices under 2,000 million | no public source | `S/Shops/PrivateShop.cs:197` | `E2E/Market/PrivateShopTests` | TESTED |
| Tax on a sale | a server setting, 0 when not set (a wiki of today's game says 3 %) | no public source | no tax and no setting | `E2E/Market/PrivateShopTests` | TESTED |
| Storage page and first password | 45 places, `000000` | [store] | `S/PlayerUtils/StorageWindow.cs:35`, `S/PlayerUtils/StoragePassword.cs:14` | `E2E/Items/StorageTests` (does not compare with 45) | TESTED |
| Storage fee | 500 yang once | [store] | 500 once per account, with the storage row in one write unit; `Game:Storage:OpenFee`; `S/PlayerUtils/StorageWindow.cs` | `E2E/PlayerUtils/ClassicBasicsTests` | CONFIRMED |
| Wait between two openings of the storage | 10 s | no public source | 10 s (`Game:Storage:ReopenSeconds`) | `E2E/PlayerUtils/ClassicBasicsTests` | TESTED |
| One market for the three kingdoms; one channel at opening | three kingdom markets, several channels | - | one of each (owner's decision); `docs/design/economy/player-market.md`, `docs/design/world/channels.md` | `E2E/Market/MarketTests` | DIFFERENT ON PURPOSE |

## 15. Horse

| Rule | Classic game | Source | Ours | Test | State |
|---|---|---|---|---|---|
| First horse | level 25, 20 archers in 30 minutes, 100,000 yang | [horse] | `content/quests/horse.quest` | CP `TheFirstHorse`, `E2E/Horses/HorseFirstTests` | PROVEN |
| Highest horse level | 40 today | [horse] | 30; `docs/design/characters/horse.md` section 4; `S/HorseRules.cs:13` | `HorseRulesTests` | DIFFERENT ON PURPOSE |
| First horse: medal and seal wait | 1 medal at the start, then a wait of 8 to 16 hours | no public source | no medal, seal after 24 hours (`content/quests/horse.quest`); `docs/design/characters/horse.md` | `E2E/Horses/HorseFirstTests` | DIFFERENT ON PURPOSE |
| Horse levels 2 to 10 and 12 to 20 by test | a medal in the bag, a wait, a ride or a hunt in the saddle, a 50 % roll | no public source | rides and hunts from the realm's own `horse_training.quest` (`docs/guide/guides/horse-training.md`; none by default); the medal is looked at and taken on a win; waits of 12 to 24 h and 16 to 32 h set at the start; a ride begins on the map of its places, another one in each kingdom, and a map change fails it, a hunt goes on over one (he arrives in the saddle); the wait is cleared at 10 and 20 | `E2E/Horses/HorseTrainingTests` | TESTED |
| Horse levels 11 and 21 by big test | a medal at the start, 30 minutes, the party's kills, a wait of 8 to 16 hours, yang and the old seal | no public source | the same; the 30 minutes end by the server's clock, also offline; levels, kills and prices stand in `content/quests/horse_training.quest` with the classic numbers | `E2E/Horses/HorseTrainingTests` | TESTED |
| Horse levels 22 to 30 | no public source shows how the classic game went from 22 to 30; the public page describes a way with fodder, with no version or date | [horse] | not built, and stays so; `docs/design/characters/horse.md` | - | UNKNOWN |
| The horse's name | Horse Sugar, 2 to 12 plain characters, 30 days, another sugar renames | no public source | the same; the click offers the menu only with sugar in the bag, otherwise it mounts | `E2E/Horses/HorseNameTests` | TESTED |
| The horse's name: the menu without sugar | the click always opens the menu and says which item is missing | no public source | the click mounts | `E2E/Horses/HorseNameTests` | DIFFERENT ON PURPOSE |
| Horse Riding Manual | from rider level 50, 50 % gives 1 riding point, always used up, a wait of 18 to 30 hours only after a success, refused with 20 unspent points or when every riding skill is at the top, the book that skips a wait works, no experience, no horse needed | no public source | the same, the numbers are options (`Game:Horse:Manual*`, our choice as default); the manual, the point, the wait and the used-up book are written in one unit | `E2E/Horses/RidingSkillsTests` | TESTED |
| Riding skills: learning | one point raises one skill by 1 from level 0, from 17 a step may jump to M1 and M1 is the end, a skill path must be chosen, a reset of the class skills does not touch them | no public source | the same; Horseback Slash, Horse Stump, Power Wave, and Arrow Storm for the ninja | `E2E/Horses/RidingSkillsTests` | TESTED |
| Riding skills: the manual's refusal for the full class | refused when the class's three skills add up to 60 | no public source | refused when every riding skill the class can learn is at M1: for the ninja that is four skills, 80 | - | DIFFERENT ON PURPOSE |
| Riding skills: use and strength | Horseback Slash from level 50, Horse Stump from 52, Power Wave from 55, the ninja's Arrow Storm from 50; strength, SP and waits are not public | [horse] | used only on a military horse, and then the only skills that work (no public source); the lowest levels and the strength are the skill table's: a row with no numbers is learnt but refuses its use with a text | `E2E/Horses/RidingSkillsTests` | not public |

## 16. The rest that is missing

| Rule | Classic game | Source | Ours | State |
|---|---|---|---|---|
| Fishing: rod, bait, cast, bite, pull | from level 30, rod worn as the weapon, bait on the rod, a bite after 10 to 40 s, a pull within 6 s; two rolls (the moment, the strength) | [fishing] | `docs/design/items/fishing.md`; `S/Fishing/`; `FishingRulesTests`, `E2E/Fishing/FishingTests` | TESTED |
| Fishing: rod points, training and the Fisherman's upgrade | 1 point in 5 to 210 pulls after a bite, 10 to 420 points, upgrade chance 100 % falling to 33 % | [fishing] | `S/Fishing/FishingRules.cs`; `FishingRulesTests` (the tables), `E2E/Fishing/FishingTests` (the upgrade, the training) | TESTED |
| Fishing: water in front | no public page says that water is checked | [fishing] | the server checks the map's water attribute along the cast, 2 to 8 m; `docs/design/items/fishing.md` section 3 | DIFFERENT ON PURPOSE |
| Fishing: the clam from a belly | no public source for the chance of a clam | [fishing] | the operator's `special_item_group.txt` group of the belly; the example in `docs/design/items/fishing.md` uses 5 % for the cheaper fish and 10 % for the others; our choice | DIFFERENT ON PURPOSE |
| Fishing: the Fishing Marble | 20 minutes, one use; it tells the fish at the bite | [fishing] | `Fishing/FishingService.cs` (`TryUseAsync`, an affect); `E2E/Fishing/FishingExtrasTests` | TESTED |
| Fishing: the Fishing Book | worn in a special place; tells the fish at the bite and a better list of fish | [fishing] | the effect `FishingBook` of `Game:Special:Kinds`, `fishWithBook`; `E2E/Fishing/FishingExtrasTests` | TESTED |
| Fishing: the campfire | put 1 m ahead, not in water, burns 40 s; a stack of fish given to it becomes the grilled item | [fishing] | `LightCampfireAsync`, `GrillAsync`; `Game:Fishing:CampfireVnum` (0: off, an NPC row); refused in water, on walls, by a portal, in a copy, a war and an arena; `E2E/Fishing/FishingExtrasTests`, `E2E/Combat/CampfireRulesTests`, `DungeonTests` | TESTED |
| Mining: the dig and its roll | a pickaxe worn as the weapon from level 30, 5 to 15 strokes of 2 s, one roll of 20 % + the pickaxe (3 to 50 %) + the skill (1 % per 4 levels, 11 % at 40), a stack of 1 to 90 ore on the ground | [mining] | `docs/design/items/mining.md`; `S/Mining/`; `MiningRulesTests` (the tables), `E2E/Mining/MiningTests` (a dig, too far at the start and at the end, a step away, a hit, the pickaxe taken off, a full bag, a relog) | TESTED |
| Mining: pickaxe points and the upgrade | 1 point for each dig that reaches its end, 6,000 to 1,536,000 points to be full, the upgrade chance 100 % falling to 33 %, given to the NPC | [mining] | `S/Mining/MiningRules.cs`; `MiningRulesTests`, `E2E/Mining/MiningTests` (the upgrade, not full) | TESTED |
| Mining: a failed upgrade | the pickaxe goes one grade down with no points (the public page of today says it loses 10 % of its points and stays) | [mining] | 10 % of the points go and the pickaxe stays; `Game:Mining:FailedUpgrade` = `OneGradeDown` is the classic rule; `docs/design/items/mining.md` | DIFFERENT ON PURPOSE |
| Mining: smelting | at least 100 raw ore, 1 spirit stone and the price in yang give 1 refined ore, 60 % at the smelter of that ore and 30 % at another, a failure loses all | [mining] | `S/Mining/MiningService.cs`, `PlayerEntity.SmeltAsync` in one write unit; `MiningRulesTests`, `E2E/Mining/MiningTests` (success, failure, a missing stone, a missing yang) | TESTED |
| Mining: the veins | veins live 7 to 15 minutes, a place makes one about each hour (59 to 62 minutes), within 100 m, kinds by weight | [mining] | the operator's `mining.json` (none by default), one timer for each place, a vein is a target no blow hurts; `docs/design/items/mining.md` | DIFFERENT ON PURPOSE |
| Mining: the Mining Guide | the book teaches the skill, one book for every level (another page counts 41 books) | [mining] | one level a success, 0 to 40, 50 % (75 % with the reading scroll), 18 to 30 h wait, 20,000 experience asked and not taken: our numbers; `E2E/Skills/SupportBookTests` | TESTED |
| Ore in jewellery: places, ores, bonus, time | a diamond opens one of 3 places and can fail; an ore of the piece's material raises its fixed bonuses; 24, 12 and 6 h, only while worn | [mining] | `docs/design/items/ore-in-jewellery.md`; 10, 20 and 40 % in all, the chances 50 and 90, 80, 70 % are our choice; `ItemDropPersistenceTests.Jewellery`, `E2E/Jewellery/JewelleryTests`; the client's tooltip is not checked | TESTED |
| Mining: the smelter on guild land | the guild's alchemist smelts its own ore at 60 % and another at 30 %; the guild keeps a cut of what a stranger pays; its owner changes the ore | [mining] | `S/Lands/LandService.Alchemist.cs`, `Quest/GuildAlchemistQuest.cs`; `E2E/Lands/GuildLandTests`; the client's item pick in the dialogue is not checked | TESTED |
| Biologist: the steps | long quests from level 30: pieces from monsters, a wait between hand-ins, a chance that a piece is accepted, a lasting bonus | [biologist] | the realm's `quests/biologist.quest`, from the page `docs/guide/guides/biologist.md` (none by default, no table ships); all in the quest's state | `E2E/Quest/BiologistTests` | TESTED |
| Biologist: our numbers | one hand-in a day, a failed one too; the chances are not public | [biologistde] | a wait of 24 hours; 60 % accepted, 90 % with the raising item, drops 5 % and 1 %: suggestions in the script of `docs/guide/guides/biologist.md` | `E2E/Quest/BiologistTests` | not public |
| Biologist: where the bonus is given | not settled by a public page | no public source | at the Biologist, when the soul stone of the step is handed in (no second NPC); the bonus is kept in a transformation and counts as its own; the realm allows each bonus with a highest value | `E2E/Quest/BiologistTests` | DIFFERENT ON PURPOSE |
| Marriage: the engagement | at the Old Lady, both level 25 or more and at most 15 apart, one kingdom, one Engagement Ring each; the asker pays 1,000,000 yang; the partner has 30 s to say yes; each gets a Wedding Ring | [marriage] [ring] | `Marriages/MarriageRules.cs`, `PlayerEntity.EngageAsync` in one write unit for both; `MarriageRulesTests`, `ItemDropPersistenceTests.Pair*`, `E2E/Marriages/MarriageEngageTests` (every condition fails once with nothing spent) | TESTED |
| Marriage: the divorce | the village guardian, after 24 h; together 500,000 yang each, alone 1,000,000 yang from the one who asks; the rings stay in the bag; a leftover ring is taken for nothing | [marriage] | `PlayerEntity.DivorceTogetherAsync`, `DivorceAloneAsync`, `HandInRingAsync`; `E2E/Marriages/MarriageDivorceTests` | TESTED |
| Marriage: the Wedding Ring | takes its user to his partner, for a part of his MP | [marriage] | `PlayerEntity.UseWeddingRing`; `Game:Marriage:RingMpPercent` (30 %); `E2E/Marriages/MarriageRingTests` (each refusal leaves the MP) | TESTED |
| Marriage: the two of one sex | a man and a woman | [marriage] | any two characters; `Game:Marriage:RequireOppositeSex` turns it back; `docs/design/social/marriage.md` | DIFFERENT ON PURPOSE |
| Marriage: a ceremony that is lost | the rings and the yang are not returned | [marriage] | returned, once, also to who was offline; `Game:Marriage:RefundOnLostCeremony`; `E2E/Marriages/MarriageWeddingTests` | DIFFERENT ON PURPOSE |
| Marriage: the ceremony | the wedding map, the Wedding Planner, the yes of the partner; it lasts until one of the two ends it | [marriage] | a copy of `Game:Marriage:WeddingMap` for each pair, with an hour's limit of ours; `E2E/Marriages/MarriageWeddingTests` | TESTED |
| Marriage: the guests of a wedding | any player may come in from any Old Lady; emotions need no mask there | [marriage] | the list of weddings at the Old Lady; our choice: the ceiling of guests, the first 20 weddings listed, the gift asking for the vows; no public source: the watcher below level 10 and the 5 potions, both options; `Game:Marriage:MaxGuests`; `E2E/Marriages/MarriageWeddingTests` | TESTED |
| Marriage: the hall's music, night and snow | set at the Wedding Planner | [marriage] [marriage-fr] | either of the two, free (no public source for both); the march needs `Game:Marriage:WeddingMusic`, empty by default; `E2E/Marriages/MarriageWeddingTests` | TESTED |
| Marriage: love points | from 50 to 100 %, with time and faster from monsters fought together, twice as fast with the Feather of Lovers | [marriage] [marriage-fr] [item-shop] | `MarriageRules.LovePoints`, `Fight` (rates and caps: our numbers, options; no daily limit unless set); `MarriageRulesTests`, `E2E/Marriages/MarriageLoveTests` | TESTED |
| Marriage: the lovers' items | six items; one worn serves both on one map; stronger with more love points | [item-shop] | the effects `Lovers*` of `Game:Special:Kinds`, `Game:Marriage:Tiers`; married pairs only; `E2E/Marriages/MarriageLoveTests` | TESTED |
| Kingdom war | an access ground for each kingdom, a key that opens the gate, two rounds on a shared ground, three falls and a player is out, a boss, a bonus for the winners | [war] | built, off by default (`Game:KingdomWar`); what no page gives is a setting (`docs/design/combat/kingdom-war.md`) | `E2E/KingdomWar/KingdomWarTests` | TESTED |
| Quiz event (OX) | staff leads it; players stand on O or X, a wrong answer puts one out, those left get a prize | [quiz], [quizde] | the same, off until `Game:Quiz:Enabled`; question times have no public source; `docs/design/events/quiz-event.md` | `E2E/Quiz/QuizTests` | CONFIRMED |
| Classic dungeons (tower, caves, dragon) | - | - | the engine exists, and pieces for some of them are built; no dungeon file ships | MISSING |
| Running stamina | falls while running after an own attack; at 0 only walking; comes back in one go; Fruit Cake, Orc Stubbornness | [Max. Endurance](https://fr-wiki.metin2.gameforge.com/index.php/Max._Endurance) | `docs/design/characters/running-stamina.md`, `Game:Stamina` | `StaminaTests`, `E2E/PlayerUtils/StaminaTests` | TESTED |
| Emotions for two, and the Emotion Mask | both consent; no (french) kiss of the same sex; emotions ask for the mask | [emotions] | seen by all around, the other is asked once; the mask only if `Game:Special:Kinds` has `EmotionMask` (no public item number); `docs/design/social/emotions.md` | E2E `EmotionTests` | PROVEN |

## WRONG and MISSING, by how much a player notices in the first ten hours

Sizes: S a few days at most, M about a week, L more. None of these changes before the owner decides; combat and pace least of all.

| # | What | State | Size | The test that would prove it |
|---:|---|---|---|---|
| 1 | Biologist: the game's own step table (the engine is built; no table ships) | UNKNOWN | S | a realm's script with the numbers of the game |
| 2 | Fishing: the Fisherman's quests | MISSING | S | E2E: a quest of the Fisherman is taken and finished |
| 3 | Classic dungeons | MISSING | L | A design page, then an E2E each |

[fear]: https://de-wiki.metin2.gameforge.com/index.php/Furcht
[berserk]: https://de-wiki.metin2.gameforge.com/index.php/Kampfrausch
[blessing]: https://en-wiki.metin2.gameforge.com/index.php/Blessing
[emotions]: https://en-wiki.metin2.gameforge.com/index.php/Emotions
[status]: https://ro-wiki.metin2.gameforge.com/index.php/Status
[status-effects]: https://de-wiki.metin2.gameforge.com/index.php/Statusver%C3%A4nderung
[exp]: https://en-wiki.metin2.gameforge.com/index.php/Experience
[exp-fr]: https://fr-wiki.metin2.gameforge.com/index.php/Exp%C3%A9rience
[party]: https://de-wiki.metin2.gameforge.com/index.php/Gruppe
[dragon]: https://en-wiki.metin2.gameforge.com/index.php/Dragon_Scroll
[leadership]: https://en-wiki.metin2.gameforge.com/index.php/Leadership
[bonuses]: https://wiki.metin2sg.com/index.php/Bonuses
[pierce]: https://de-wiki.metin2.gameforge.com/index.php/Chance_auf_durchbohrenden_Treffer
[aspd]: https://de-wiki.metin2.gameforge.com/index.php/Angriffsgeschwindigkeit
[training]: https://en-wiki.metin2.gameforge.com/index.php/The_training
[master]: https://metin2-us.fandom.com/wiki/Skill_book
[book]: https://en-wiki.metin2.gameforge.com/index.php/Skill_Book
[books-sg]: https://wiki.metin2sg.com/index.php/Books
[combo]: https://en-wiki.metin2.gameforge.com/index.php/Combo
[combo-de]: https://de-wiki.metin2.gameforge.com/index.php/Combo
[fuehrung]: https://de-wiki.metin2.gameforge.com/index.php/F%C3%BChrung
[soul]: https://en-wiki.metin2.gameforge.com/index.php/Soul_Stone
[aura]: https://en-wiki.metin2.gameforge.com/index.php/Aura_of_the_Sword
[potion]: https://en-wiki.metin2.gameforge.com/index.php/Red_Potion(S)
[rank]: https://en-wiki.metin2.gameforge.com/index.php/Rank
[zen]: https://en-wiki.metin2.gameforge.com/index.php/Zen_Bean
[upgrade]: https://en-wiki.metin2.gameforge.com/index.php/Upgrade_Items
[metin]: https://en-wiki.metin2.gameforge.com/index.php/Metin:List
[guild]: https://en-wiki.metin2.gameforge.com/index.php/Guilds
[guildland]: https://pt-wiki.metin2.gameforge.com/index.php/Terreno_de_Guild
[magic-stone]: https://en-wiki.metin2.gameforge.com/index.php/Magic_Stone
[shop]: https://en-wiki.metin2.gameforge.com/index.php/Private_Shop
[silk-bundle]: https://de-wiki.metin2.gameforge.com/index.php/Seidenb%C3%BCndel
[store]: https://en-wiki.metin2.gameforge.com/index.php/Storekeeper
[horse]: https://en-wiki.metin2.gameforge.com/index.php/Horse
[goldfish]: https://en-wiki.metin2.gameforge.com/index.php/Grilled_Goldfish
[dye]: https://en-wiki.metin2.gameforge.com/index.php/White_Hair_Dye
[reset]: https://en-wiki.metin2.gameforge.com/index.php/Skill_Reset_Document
[resetpt]: https://pt-wiki.metin2.gameforge.com/index.php/Pergaminho_da_Habilidade
[resetde]: https://de-wiki.metin2.gameforge.com/index.php/Fertigkeit-Neuverteilung
[oldlady]: https://de-wiki.metin2.gameforge.com/index.php/Fertigkeiten_zur%C3%BCcksetzen
[fishing]: https://en-wiki.metin2.gameforge.com/index.php/Fishing
[mining]: https://en-wiki.metin2.gameforge.com/index.php/Mining
[biologist]: https://en-wiki.metin2.gameforge.com/index.php/Biologist_Quests
[marriage]: https://de-wiki.metin2.gameforge.com/index.php/Heirat
[ring]: https://en-wiki.metin2.gameforge.com/index.php/Engagement_Ring
[marriage-fr]: https://fr-wiki.metin2.gameforge.com/index.php/Le_Mariage
[item-shop]: https://en-wiki.metin2.gameforge.com/index.php/Item-Shop
[goldkey]: https://en-wiki.metin2.gameforge.com/index.php/Gold_Key
[silverkey]: https://en-wiki.metin2.gameforge.com/index.php/Silver_Key
[quiz]: https://en-wiki.metin2.gameforge.com/index.php/OX-Competition
[quizde]: https://de-wiki.metin2.gameforge.com/index.php/OX
[skillpower]: https://de-wiki.metin2.gameforge.com/index.php/Vorlage:F%C3%A4higkeitskonstante
[apprentice]: https://de-wiki.metin2.gameforge.com/index.php/Lehrlingstruhe
[smith]: https://de-wiki.metin2.gameforge.com/index.php/Dorfschmied
[inventory]: https://de-wiki.metin2.gameforge.com/index.php/Inventar
[hitpoints]: https://de-wiki.metin2.gameforge.com/index.php/Trefferpunkte
[biologistde]: https://de-wiki.metin2.gameforge.com/index.php/Die_Forschung_des_Biologen
[goldchest]: https://en-wiki.metin2.gameforge.com/index.php/Gold_Treasure_Chest
[silverchest]: https://en-wiki.metin2.gameforge.com/index.php/Silver_Treasure_Chest
[goldkeyde]: https://de-wiki.metin2.gameforge.com/index.php/Goldener_Schl%C3%BCssel
[combination]: https://en-wiki.metin2.gameforge.com/index.php/Combination_of_Buffing_Items
[war]: https://de-wiki.metin2.gameforge.com/index.php/Reichsschlacht
