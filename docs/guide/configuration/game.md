# Game Settings

The [`Hosting`](common.md#hosting) settings also apply, among them `Hosting:MaxConnectionsPerIp` (connections per IP, counted by this server alone) and the login failure limits (`Hosting:MaxLoginFailuresPerIp` and the others, counted by the auth and the game servers together).

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`maps`|`string[]`||`true`|`["metin2_map_a1","metin2_map_b1","metin2_map_c1"]`|Maps this core is handling|


## Auth

Section: `Auth`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`BaseUrl`|`string`|`http://localhost:5000`|`false`|`http://auth:5000`|Http endpoint base for communicating with the auth server (the check of a delete code). Use an internal address; never publish this port|
|`Credential`|`string`||outside Development|a random value of 32 or more characters|Shared with the auth server (the same value in both). From 32 to 256 printable characters. Never put it in the repository|
|`CredentialFile`|`string`||`false`|`/run/secrets/pallasite-auth-credential`|Path of a file that holds the credential (a mounted secret); used instead of `Credential` when set|

Without the credential the game still asks, without one, and the auth server refuses (outside Development): deleting a character is then refused with the normal failure answer. In the single-process mode (`Executables/Single`) no HTTP and no credential are used. The Aspire AppHost generates one and gives it to both servers.

## Game

Section: `Game`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Game:InGameShop`|`string`|`https://example.com/`|`false`|`https://example.com/`|URL that will be opened when the client clicks on the item shop|
|`Game:ZenBeanItem`|`uint`|`70102`|`false`|`70102`|The Zen Bean: used while the rank is negative it gives back up to 500 rank points, never past zero, and is used up; `0` = none|
|`Game:Rates:TimedExpBonusCap`|`int`|`100`|`false`|`100`|The most the timed experience bonuses (30-minute ring, potions, grilled fish) give together, in percent; one that alone gives more keeps its own|
|`Game:PlayerSnapshotSeconds`|`int`|`30`|`false`|`60`|Seconds between saves of each online player (position, gold, level...) through the write-behind queue. A crash loses at most this much of the player; gold changes are saved at once|
|`Game:TickRate`|`int`|`100`|`false`|`50`, `25`|Ticks of the world a second, `25` (the original's) to `100`; outside it the start fails. The game goes at the same speed at any rate (regeneration, attacks, movement, affects, respawns). A lower rate costs less CPU and answers later: a packet waits up to one tick (40 ms at 25), and a connection runs one packet a tick of those that are not movement or combat (items, chat, shops)|
|`Game:DefaultLanguage`|`string`|`pt`|`false`|`en`|Language of the server's texts (and the NPC names) for an account that never chose one: `pt` (European Portuguese) or `en`; anything else fails the start. A player changes it with `/language pt\|en`, kept with the account (auth database) for the next logins|

## Data

Section: `Game:Data`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`NameEncoding`|`string`|`windows-1252`|`false`|`EUC-KR`|The code page of the names the players read: `TranslatedName` in `item_proto` and `mob_proto`. The internal `Name` is always EUC-KR (the drop files find items by it). The default reads Portuguese and the other Western names with their accents; `EUC-KR` is for data that keeps the Korean names. The two cannot be told apart by looking at the bytes (the bytes of "çã" are also one Korean character), so the realm says which it is. An unknown name is a warning and the default is used.|

## Commands

Section: `Game:Commands`

| Key          | Type   | Default | Required | Examples | Notes                                                                                                                                   |
|--------------|--------|---------|----------|----------|-----------------------------------------------------------------------------------------------------------------------------------------|
| `StrictMode` | `bool` | `false` | `false`  | `true`   | Will throw exceptions (and maybe disconnect the player) when commands fail. Used for testing. Otherwise sends chat messages in response |

### Skills

Section: `Game:Skills`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`GenericSkillBookId`|`uint`|`50300`|`false`|`50300`|Skill book id that is used when creating a specific skill book for a skill|
|`SkillBookStartId`|`uint`|`50400`|`false`|`50400`|Identifier for iterating over skill book ids|
|`LeadershipBookStartId`|`uint`|`50301`|`false`|`50301`|The first of the three Leadership books: to M1, M1 to G1, G1 to P|
|`LanguageBookStartId`|`uint`|`50311`|`false`|`50311`|The first of the three language books: Shinsoo, Chunjo, Jinno. One book for every level up to 20; a read costs `SkillBookNeededExperience` and sets the wait like the other books. The chance is the book's second value in percent; without one, 35|
|`ComboBookStartId`|`uint`|`50304`|`false`|`50304`|The first of the three Combo books (level 1 from player level 30, level 2 from 50). The chance of a read is the book's first value in the item table, in percent; without one, 35|
|`MiningGuideId`|`uint`|`50600`|`false`|`50600`|The Mining Guide, the only book of the Mining skill. 0: none|
|`SkillBookNeededExperience`|`int`|`20000`|`false`|`20000`|Experience a skill book asks for and takes. At the last level it asks for none and takes none (the wait, the chance and the number of reads stay)|
|`SkillBookDelayMin`|`int`|`64800`|`false`|`64800`|Minimum delay to wait after using a skill book|
|`SkillBookDelayMax`|`int`|`108000`|`false`|`108000`|Maximum delay to wait after using a skill book|
|`CastWindowMs`|`int`|`3500`|`false`|`3500`, `0`|How long after an attack skill is used its hits still count, in ms, for a skill that [`skill_motions.csv`](skill-motions.md) does not list (every skill when the realm has no such file). Generous on purpose: the longest motion is 2.8 s. `0` turns the check off|
|`CastWindowMarginMs`|`int`|`500`|`false`|`500`|What the network may add to the time of the last hit of a skill before its hits are refused|
|`ExtraTargets`|`map byte to text`|`{47: "2 + floor(6 * k)", 140: "5"}`|`false`|`{"47": "2 + floor(6 * k)"}`|The extra targets (`AddFlyTargeting`) one shot of the skill may add: a formula of the skill's power `k`. A skill not listed takes none|
|`MotionRepeats`|`map byte to text`|`{46: "2 + floor(6 * k)"}`|`false`|`{"46": "2 + floor(6 * k)"}`|The most loops the move packet of the skill may carry (at most 15; more are cut to this). A skill not listed: no check|
|`Leaps`|`map byte to int`|`{32:100, 36:100}`|`false`|`{"32": 0}`|Skills that end behind their victim (the ninja's 32 and 36 in the classic), with the units past the victim. When one is used on a victim it may hurt, the server puts the player there once, on ground the straight line allows (else on this side of the victim), and tells the clients as it does a push; a victim farther than 1000 units, a wall on the line or a cell without PvP gives no leap. Not listed: the skill does not move its user. The settings are added to the built-in ones, so an empty list turns nothing off: give a skill `0` to turn its leap off. The skill's range and wait bound how far and how often|
|`WardAndBoost:Enabled`|`bool`|`false`|`false`|`false`|The seventh and eighth skills (`docs/design/combat/ward-and-boost.md`), against players only. Skill numbers 221 to 228 (ward) and 231 to 238 (boost): the start fails if `skilltable.txt` uses one. Read at start|
|`WardAndBoost:WardMaxPercent`|`int`|`30`|`false`|`30`|What a ward at P takes off its skill, 0 to 100|
|`WardAndBoost:BoostMaxPercent`|`int`|`20`|`false`|`20`|What a boost at P adds to its skill, 0 to 100|
|`WardAndBoost:WardManualId, BoostManualId, WardBookId, BoostBookId, SoulStonePlusId, RemovingScrollId`|`uint`|`0`|`false`|`0`|The realm's items: the two manuals, the two books, the Soul Stone+ and the removing scroll. 0: none. Each number once|
|`HitsPerTarget`|`map byte to int`|`{1:3, 33:3, 46:7, 139:10, 140:5}`|`false`|`{"1": 3}`|Hits one use of the skill (its number) may land on the same victim, by attack packet, shot or area. Any skill not listed: `1`|
|`DefaultMaxHit`|`int`|`12`|`false`|`8`|Hits one use lands over all its victims when the skill table gives no `MaxHit` (`0`). Never unlimited|
|`MaxTargetsPerCast`|`int`|`16`|`false`|`10`|Most different victims one use may reach|
|`CooldownSaveSeconds`|`int`|`5`|`false`|`10`|A skill's wait is saved with the player, to go on after a relog, when more than this many seconds are left|
|`StatusIntervalSeconds`|`int`|`3`|`false`|`2`|Seconds between the hits of poison and fire|
|`PoisonTicks`|`int`|`10`|`false`|`10`|Hits of a poison|
|`FireTicks`|`int`|`5`|`false`|`5`|Hits of a burn|
|`PoisonRatePlayer`|`int`|`50`|`false`|`50`|Per mille of the maximum HP a poison takes on a player each hit, less the player's poison reduction|
|`PoisonRateByRank`|`int[]`|`[80,50,40,30,25,1]`|`false`||Per mille of the maximum HP a poison takes on a monster each hit, by rank (pawn to king)|
|`PoisonLevelChance`|`int[]`|`[100,90,80,70,50,30,10,5,0]`|`false`||Percent chance a poison takes on a victim of a higher level, by levels of difference (the last entry for more). The same level or lower always takes|
|`SlowPoints`|`int`|`30`|`false`|`30`|Movement speed points a slow takes away|
|`CrushStunSeconds`|`int`|`4`|`false`|`4`|Seconds a skill that throws its victim stuns the one it was aimed at|
|`BonusStunSeconds`|`int`|`2`|`false`|`3`|seconds a stun lasts on a player when the stun bonus of the worn items fires (the classic's number)|
|`BonusStunMonsterSeconds`|`int`|`4`|`false`|`3`|the same on a monster (the classic's number)|
|`BonusSlowSeconds`|`int`|`20`|`false`|`6`|seconds a slow lasts when the slow bonus of the worn items fires (the classic's number). In an arena match the first slow on a player lasts 4 seconds at most, the second half of that and the third none, inside 10 seconds|
|`ShotPassMs`|`int`|`175`|`false`|`200`|milliseconds between two arrows of a looped motion (the double shot): the window of the cast grows by this for each arrow after the first. 0 keeps the window at the row's time|
|`ChainLightningSteps`|`map int to int`|`{1:2, 9:3, 19:4, 24:5}`|`false`|`{"1": 2}`|How many victims one use of the chain lightning strikes, by skill level: the lowest level of each step and its count. Below the first step: none|
|`ChainLightningDelayMs`|`int`|`200`|`false`|`200`|Wait between one victim of the chain lightning and the next, in milliseconds|
|`ChainLightningRange`|`int`|`1000`|`false`|`1000`|How far from the last victim the chain lightning looks for the next, in units|
|`MuyeongFirstPulseMs`|`int`|`1000`|`false`|`1000`|Wait before the toggle that strikes on its own (Muyeong) first strikes, in milliseconds|
|`MuyeongPulseMs`|`int`|`3000`|`false`|`3000`|Wait between its strikes, in milliseconds|
|`MuyeongRange`|`int`|`1000`|`false`|`1000`|How far from its user it looks for a victim, in units|
|`CrushSlideLength`|`int`|`200`|`false`|`200`|Units a skill that throws its victim throws it, away from the user, or as far as the ground allows|
|`CrushLongMultiplier`|`int`|`2`|`false`|`2`|How many times as far a long throw goes|
|`AmbushBehindAngle`|`int`|`35`|`false`|`35`|Degrees under which a hit counts as from behind, judged from where the two stand: between the way the victim faces and the direction from the attacker to the victim (0 straight behind, 180 in front; the attacker's own facing does not count)|
|`AmbushBehindAdjust`|`double`|`1.5`|`false`|`1.5`|The ambush's multiplier from behind|
|`AmbushOtherAdjust`|`double`|`1.0`|`false`|`1.0`|The ambush's multiplier from the side|
|`AmbushDaggerAddition`|`double`|`0.5`|`false`|`0.5`|What a dagger adds to the ambush's multiplier|
|`FastAttackDaggerAdjust`|`double`|`1.35`|`false`|`1.35`|What a dagger multiplies the fast attack's damage by|

### Rates

Section: `Game:Rates`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Exp`|`{From, Rate}[]`|empty (x1)|`false`|`[{"From":1,"Rate":250},{"From":70,"Rate":200},{"From":99,"Rate":100}]`|Experience rate in percent by level range: a band applies from its `From` level up to the next band (any order). The rate is the one of the level of the character that gets the experience (the killer and, in a party, each member near the kill). A level below the first band is x1, and so is everything with no list. Applied to the experience of a kill, after the level difference and before it is added; the experience of quests is not multiplied. `From` of 0 or more and `Rate` from 0 to 100000, or the start fails. The launch profile (`appsettings.json` of `Game`) is x2.5 from level 1 to 69, x2 from 70 to 98 and x1 from 99. The rates in force are in the management API's `GET /status`, under `rates`|
|`Item`|`int`|`100`|`false`|`150`|Rate in percent of the items that fall by chance from monsters and stones (100 is x1): it multiplies the chance of every item drop, as the last step of the chance, after the premium, the gloves and the mall bonuses. `0` to `100000` or the start fails. The launch value is the owner's, and the default changes nothing. See `docs/design/items/drop-rates.md`|
|`GoldDrop`|`int`|`100`|`false`|`150`|Rate in percent of the chance that a kill drops yang (100 is x1), applied to the final chance, after the level difference. It is not capped at 100: the roll is 1 to 100. `0` to `100000` or the start fails|
|`GoldAmount`|`int`|`100`|`false`|`150`|Rate in percent of each pile of yang a kill drops, and of the amount of a yang entry (item number 1) of an item table (100 is x1; the chance of that entry does not follow `Item`, and a rate of 0 makes none). Yang that players drop, quest rewards and the shop are not changed. `0` to `100000` or the start fails. The three rates are in `GET /status`, under `rates`|
|`PartyBonus`|`int[]`|empty (`[12,18,26,40,53,70,100]`)|`false`|`[12,18,26,40,53,70,100]`|Extra experience in percent for a kill shared by a party, for 2, 3, ... 8 members sharing it (members online, alive, on the same map and within 5000 units of the monster). Exactly seven values from 0 to 1000, or none for the default (the numbers of the public wiki's experience page), or the start fails. After 30 minutes since the party was formed 5 points more are added. The leader chooses how the pool is split: equal parts (the default) or by level. See `docs/design/social/party-experience.md`|
|`PartyTakePartSeconds`|`int`|`120`|`false`|`120`|Seconds a party member counts as taking part after hitting a monster, being hit by one, healing, blessing or cleansing another member. One who has not shares no experience of a kill and does not count for the party bonus. 0 to 3600; 0 turns the rule off. See `docs/design/social/party-taking-part.md`|
|`PartyBlessingMaxSeconds`|`int`|`300`|`false`|`300`|The most seconds a blessing on another member counts as taking part, however long the blessing lasts (it counts at least `PartyTakePartSeconds`). 0 to 3600|
|`PartyTimeBonusMinutes`|`int`|`60`|`false`|`60`|Minutes a party has to be together for `PartyTimeBonusPercent` more experience, once, kept while the party lives. 0 turns it off. See `docs/design/social/party-roles.md`|
|`PartyTimeBonusPercent`|`int`|`5`|`false`|`5`|The experience the time together gives, in percent, added to the bonus of the number of members|

### Death

Section: `Game:Death`. The experience a death by a monster takes when the character restarts on the spot (design: `docs/design/characters/game-loop-and-balance.md`, 2.5). Never taken: in the city, by a player, in a duel, a guild war or a match, below `MinLevel`, at the top level. The effect 511 (the item that gives it is used from the bag) spares one loss and is used up only then. Leaving the game dead counts as restarting on the spot.

|Key|Type|Default|Required|Example|Description|
|-|-|-|-|-|-|
|`Enabled`|`bool`|`true`|`false`|`true`|False: a death never takes experience|
|`OneIn`|`int`|`3`|`false`|`3`|One death in this many takes experience. 1 to 1000|
|`SharePercent`|`int`|`0`|`false`|`0`, `3`|a share that is the same at every level, 1 to 100. `0` (the default): the share comes from `Bands`. 0 to 100|
|`Bands`|list|empty (the classic bands)|`false`|`[{"From":10,"Percent":4}]`|the share of the experience the next level needs that a death takes, from each level on. Empty: the classic bands, 4 % from level 10, 3 % from 28, 2 % from 45, 1 % from 63. What you write replaces them (it does not add to them). `From` 1 to 250, `Percent` 0 to 100|
|`MinLevel`|`int`|`10`|`false`|`10`|Nothing is lost below this level. 1 to 250|
|`CapBase`|`long`|`800000`|`false`|`800000`|The most one death takes, times the experience rate of the level (`Game:Rates:Exp`, 100 = x1). The level never goes down and the experience of the level goes to 0 at most|
|`HalfLossItems`|list of item numbers|empty (then `[70012]`, the Goddess Tear)|`false`|`[72001]`|A worn item of this list (in one of the two special places) halves the experience a death takes, after the cap. It is not used up. A list replaces the classic one. Each number from 1, up to 100 items|

#### Items lost with a negative rank

Section: `Game:Death:Items`. A death may leave items of a character with a negative rank on the ground (design: `docs/design/combat/pvp-modes.md`). Not in a duel, a guild war or an arena match.

|Key|Type|Default|Required|Example|Description|
|-|-|-|-|-|-|
|`Enabled`|`bool`|`true`|`false`|`true`|False: a death never takes items|
|`MinLevel`|`int`|`50`|`false`|`50`|Nothing is lost below this level. 1 to 250|
|`Bands`|list|empty (the four ranks of the public wiki)|`false`|`[{"AtOrBelow":-1,"BagPercent":12.5,"BagItems":3,"WornPercent":2,"WornItems":1}]`|From which rank points down (as the client shows them, -20000 to -1) which chances and limits count. `BagPercent` and `WornPercent` 0 to 100, decimals allowed; a roll that wins takes 1 to `BagItems` (0 to 200) or 1 to `WornItems` (0 to 30). Empty: from -1, 20 % and 5, 5 % and 1; from -4000, 40 % and 10, 10 % and 2; from -8000, 60 % and 20, 30 % and 3; from -12000, 80 % and 40, 40 % and 4. What you write replaces them|
|`GuardItems`|list of item numbers|empty (then `[70049]`, Lucy's Ring)|`false`|`[12345]`|Items that protect the others: while one of these is worn, a roll that wins takes only that item, in place of everything else. A list replaces the classic one. Each number from 1, up to 100 items|

### Special

Section: `Game:Special`. The two special equipment places and what the items worn in them do (design: `docs/design/items/special-slots.md`). The bonuses an item gives by its own applies come from the item data and need no entry here; an entry gives an item a rule of the server.

|Key|Type|Default|Required|Example|Description|
|-|-|-|-|-|-|
|`Kinds`|list|empty (the classic kinds)|`false`|see below|The kinds of special items. Each has a `Name` (unique), the `Items` (item numbers, none in two kinds) and optionally an `Effect` and a `Percent`. Two worn items of one kind are refused, and so are two of the same item. Empty: the three kinds of the original (see below). Writing the list **replaces** them: copy the ones you still want|
|`ClassicItems`|`bool`|`true`|`false`|`false`|One switch for the four lists that are classic when empty: `Fireworks`, `Kinds`, `Game:Death:HalfLossItems` and `Game:Death:Items:GuardItems`. `false`: an empty list means that no item does it. A list of your own counts either way|
|`Fireworks:N:Item`, `:Kind`|list|empty (then 50100 to 50106, kinds 7 to 13)|`false`|`50100`, `7`|The items that are [fireworks](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/fireworks.md) and what the client draws: `7` to `12` the six colours, `13` Christmas. A list replaces the classic one, up to 100 items|
|`FireworkWaitMs`|`int`|`1000`|`false`|`0`, `5000`|The least time between two fireworks of one player, `0` to `60000`; one too soon is not used up|
|`PutOnAfterAttackMs`|`int`|`1500`|`false`|`1500`|Putting a special item on is refused for this long after the player's own attack or skill. 0 to 60000|
|`WarnMinutes`|`int`|`5`|`false`|`5`|The player is told this many minutes before a worn item runs out. 0 to 1440 (0: no warning)|
|`SaveMinutes`|`int`|`10`|`false`|`10`|How often the time left of a worn item is saved. It is also saved when the item is taken off and at a logout (not at a map change). 1 to 1440|

The effects (a name from this closed list; a wrong name, a missing or surplus `Percent`, or an item in two kinds stops the start with a text that names the entry):

|Effect|`Percent`|What it does|
|-|-|-|
|`Experience`|1 to 1000, required|More experience from kills. Two bonuses (two worn items, or one and the shop's) are each on the result of the last: 50 and 20 give x1.8|
|`DropChance`|none|The chance of the items of a kill is doubled, once whatever else gives it (a bought status, other gloves)|
|`YangChance`|none|The chance that a kill drops yang is doubled, up to 100 % (the chance, not the amount)|
|`ThirdHand`|none|The yang of a kill goes straight to the purse (a purse that cannot take it leaves the pile on the ground)|
|`RankByTime`|none|A negative rank recovers 12 points a minute instead of 6|
|`RankByKill`|none|A negative rank gains 1.4 a kill instead of 0.7|
|`LeaderBook`|1 to 100, required|Worn by the leader of the party: that many points more of party experience when he shares the kill|
|`MoveSpeed`|1 to 100, required|That many points of movement speed more, on top of the item's own applies|
|`LoveFeather`|none|The Feather of Lovers: a pair's love points grow faster while both are in the game and one of the two wears it|
|`LoversPierce`, `LoversCritical`, `LoversExperience`, `LoversGuard`, `LoversAttack`, `LoversDefence`|none|The lovers' items of a married pair, against monsters only; the numbers are `Game:Marriage:Tiers`|
|`EmotionMask`|none|The Emotion Mask: with such a kind in the list, every emotion asks for a worn item of it|
|`HideRank`|none|The Fugitive's Cape: the rank shows as neutral, and the shown rank says who may hit whom|
|`StaminaSaver`|1 to 100|The Orc Stubbornness: the running stamina falls so much less|
|`LanguageRing`|none|The Language Ring: whoever wears it reads every kingdom's language, and every kingdom reads him|

The keys `AlignmentByTimeItem`, `AlignmentByKillItem` and `DoubleDropItem` of this section are gone: the server ignores them and the start logs a warning for each one that is still written. They are the entries below (`RankByTime`, `RankByKill`, `DropChance`).

The yang of a kill is taken in one write: if the database refuses it, the yang falls to the ground as it does without the third hand.

The classic kinds, used when `Kinds` is empty: `rank-by-time` (item 70050, `RankByTime`), `rank-by-kill` (70051, `RankByKill`), `double-items` (70043, 72004 to 72006, `DropChance`), `experience` (70005, 72001 to 72003, `Experience`, 50), `fugitive-cape` (70048, `HideRank`), `orc-stubbornness` (70040, `StaminaSaver`, 50), `leader-book` (70003, `LeaderBook`, 30) and `language-ring` (70006, 70047, 71005 to 71007, `LanguageRing`). A list of your own replaces all of them, so write in it the ones you keep.

A full example (the item numbers are an example: write the ones of your item data):

```json
{
  "Game": {
    "Special": {
      "PutOnAfterAttackMs": 1500,
      "WarnMinutes": 5,
      "SaveMinutes": 10,
      "Kinds": [
        { "Name": "rank-by-time", "Items": [70050], "Effect": "RankByTime" },
        { "Name": "rank-by-kill", "Items": [70051], "Effect": "RankByKill" },
        { "Name": "double-items", "Items": [70043], "Effect": "DropChance" },
        { "Name": "experience-ring", "Items": [71001, 71002], "Effect": "Experience", "Percent": 50 },
        { "Name": "diligence-medal", "Items": [71003], "Effect": "Experience", "Percent": 20 },
        { "Name": "lucky-coin", "Items": [71004], "Effect": "YangChance" },
        { "Name": "leader-book", "Items": [70003], "Effect": "LeaderBook", "Percent": 30 },
        { "Name": "language-ring", "Items": [70006, 70047, 71005, 71006, 71007], "Effect": "LanguageRing" },
        { "Name": "plain-ring", "Items": [71008, 71009] }
      ]
    }
  }
}
```

### Belts

Section: `Game:Belts`. Belts and their own bag, not classic (design: `docs/design/items/belts.md`).

|Key|Type|Default|Required|Example|Description|
|-|-|-|-|-|-|
|`Enabled`|`bool`|`false`|`false`|`true`|Whether belts can be worn. Read when the item table loads|
|`Cells`|list of numbers|empty (then `[0,1,2,4,6,9,12,16]`)|`false`|`[0,2,4,8]`|Open cells of the belt's bag by the grade of the belt; the last entry counts for every higher grade. Each 0 to 16|
|`BagStart`|`int`|`242`|`false`|`224`|The first item position of the belt's bag. 242 is our choice: set it to the value of the client in use, and do not change it on a running realm. 212 to 1000; the quick bar reaches positions up to 255|

### Sash

Section: `Game:Sash`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`MaxAbsorption`|`int`|`20`|`false`|`20`, `15`|The most a sash absorbs, in percent (BAL-11), from `1` to `25` (the original's maximum) or the start fails. A combination never gives more, and a sash that already has more (an older one) counts as this where its bonus is read and in the window; the item itself is not changed, so raising the value later gives it back. The value in force is in the management API's `GET /status`, under `sash.maxAbsorption`|

### Drops

Section: `Game:Drops`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`OwnershipSeconds`|`int`|`30`|`false`|`10`|Seconds only the killer (or a member of the killer's party, for the killer) can pick up a monster item drop. The original uses 10, raised to 30 in its Europe locales; 30 is this project's choice; `0` = no ownership (negative values count as `0`). Ground items disappear after 5 minutes (gold dropped by a player after 150 s)|
|`NothingWithoutExperience`|`bool`|`false`|`false`|`false`|On: a monster whose experience is 0 gives nothing (no drops from the tables, no yang, no alignment), as the classic game. Quest items and a dungeon's copies keep their own rules. The start logs how many monsters with drops of their own have no experience, so you see what you would lose|

### PvP modes

Section: `Game:Pvp` (`docs/design/combat/pvp-modes.md`). Read at start.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Modes`|`bool`|`false`|`false`|`true`|The classic PvP modes (`/pkmode`): peaceful, revenge, free and guild, the mark of an attacker and the protection of the low levels. The shipped game configuration turns it on. Off: in one kingdom only a duel or a war allows a hit, and every player is sent as peaceful|
|`ProtectBelowLevel`|`int`|`15`|`false`|`15`, `30`|Below this level a player is protected (0 to 255): on a map of its own kingdom nobody hits it and it hits nobody, a duel apart; it cannot choose a mode|
|`MarkSeconds`|`int`|`30`|`false`|`30`|How long the mark of an attacker lasts from the hit that set it (1 to 3600); a hit while marked does not renew it|
|`HomeMaps`|`map`|the villages and the maps beside them of the three kingdoms|`false`|`{"metin2_map_a1":"SHINSOO"}`|The kingdom each map belongs to; a map not listed is neutral. A map this server does not load is a warning at start|
|`ForeignMapDamagePercent`|`int`|`90`|`false`|`90`|The share of the damage a player does while he stands on a map of another kingdom (a map of `HomeMaps` that is not his own), 0 to 100: the classic's 90. It covers hits, shots, skills, poison, fire and reflected damage, against players and monsters; a map not listed (neutral, dungeon, war, arena) never counts. 100 turns it off|

### Battle

Section: `Game:Battle`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`MobDamageRate`|`int`|`100`|`false`|`150`|Percent of every monster hit on a player, applied first in the attack bonus, before the element resistance. Same as the original's `mob_dam` event flag: change it for an event; a configuration reload applies at once. Cannot be negative: the start fails, and a reload with a negative value is refused with a warning, keeping the previous rate|
|`MobAttackSpeed`|`bool`|`true`|`false`|`false`|A monster hits at the pace of its attack motion: the mean length of its `NORMAL_ATTACK` motions (weighted by the 4th column of its motion list, as the client picks one) × 100 / its mob_proto attack speed, the time the client takes to play the blow, kept between 0.25 and 5 s (the start counts the ones kept at a bound in one warning). A monster without a usable attack motion hits every 2 s, and the start counts those in one warning. `false`: every monster hits every 2 s. A reload applies from each monster's next hit. After a stall it hits once, not the hits it missed|
|`MinAttackIntervalMs`|`int`|`2000`|`false`|`0`|The classic's pace of the monsters: the wait between two blows is the longer of this many milliseconds scaled by the attack speed (at 100 or more `this x 100 / speed`, under 100 `this x (200 - speed) / 100`: 2 s at 100, 1.33 s at 150, 2.8 s at 60) and the length of the attack motion, which the speed does not scale; kept between 0.25 and 5 s. The speed is limited to 250. The same for every rank, archers and magic monsters. Slowness never slows the blows. `0`: only the motion at the speed, as before (monsters then hit about 1.4 times as often as the classic). Monsters' skills keep their own times. No effect with `MobAttackSpeed` off. A change applies from each monster's next blow|
|`MaxKnockbackUnits`|`int`|`1000`|`false`|`1000`|The longest knockback of a player victim the server takes from the client's claim, in game units (100 to 2500). The end is always the server's: it marches the free ground from its own place of the victim along the line, and stops at the claim, at this length, at a wall, a safe zone or the entry of a copy. A longer claim is cut (debug log). Read at start|
|`MaxKnockbackMonsterUnits`|`int`|`1300`|`false`|`1300`|The same for a monster victim (100 to 2500). Read at start|
|`ElementApplyCap`|`int`|`20`|`false`|`15`|Highest element apply (attack bonus against an element, applies 94 to 99, or one of the six element resistances) an item proto should have. At startup, each proto above it logs one warning. The original's protos go up to 10. Cannot be negative|
|`RegenBonusScalePercent`|`int`|`100`|`false`|`100`|How much of an item's `HP_REGEN` and `SP_REGEN` bonus counts, in percent: at 100 an item of 30 % makes each natural regeneration step 30 % bigger. The public sources give the bonus values and not the way it is counted: this is the server's own choice. Applies from a player's next login|
|`ExpDoubleFactor`|`int`|`2`|`false`|`2`|How many times the experience of a kill a lucky one gives, for a player whose items give `EXP_DOUBLE_BONUS` (its value is the chance in percent). The server's own reading of a bonus the public sources only call a chance to double. Applies from a player's next login|
|`MonsterRegen`|`bool`|`false`|`false`|`true`|Monsters recover life by their data (`RegenDelay` seconds, `RegenPercentage` of the life) after `MonsterRegenIdleSeconds` with no hit from either side. Off: nothing recovers. Read at start (`docs/design/monsters/monster-regeneration.md`)|
|`MonsterRegenIdleSeconds`|`int`|`10`|`false`|`10`|Seconds without a hit taken or dealt after which a hurt monster is out of combat and starts to recover|
|`MonsterRegenStones`|`bool`|`false`|`false`|`false`|Whether metin stones recover too. The data gives them 1 to 2 %, but the stones are broken in shifts by many groups, so by default the damage stays until they break|
|`Aggro:RangedHitFactor`|`double`|`1.2`|`false`|`1.2`|Who a monster fights when several hit it: each has a weight, apart from the damage that shares the drops and the experience. A hit adds its damage times its kind's factor; this one is a plain hit with a bow. The factors are finite and above 0. Read at start|
|`Aggro:MagicFactor`|`double`|`1.2`|`false`|`1.2`|The factor of magic|
|`Aggro:RangedSkillFactor`|`double`|`1.5`|`false`|`1.5`|The factor of a skill at a distance; every other hit counts 1|
|`Aggro:TargetFactor`|`double`|`1.2`|`false`|`1.2`|What the present target does counts this many times more|
|`Aggro:HoldMs`|`int`|`3000`|`false`|`3000`|After a target is set (the same one too), nobody takes the monster for this long. Then another takes it when his weight goes over the highest any of this fight has reached|
|`Aggro:StepMs`|`int`|`40`|`false`|`40`|The step of a chase (the monster moving after its target, or wanting to with no way to it; standing and fighting nothing falls), on the clock whatever the tick rate: at each one the target's weight falls by its level / `DecayLevelDivisor` + `DecayFlat`, never under 0, and if it fell under the weight of another who is alive and within `SwitchRange`, the heaviest of them takes the monster|
|`Aggro:DecayLevelDivisor`|`int`|`3`|`false`|`3`|See `StepMs` (above 0)|
|`Aggro:DecayFlat`|`int`|`1`|`false`|`1`|See `StepMs`|
|`Aggro:SwitchRange`|`int`|`5000`|`false`|`5000`|See `StepMs`, in game units|
|`Aggro:LeaderShareDivisor`|`int`|`2`|`false`|`2`|A hit on a group's leader gives each other monster of the group its weight divided by this, which it does not pass on|
|`Aggro:MemberShareDivisor`|`int`|`3`|`false`|`3`|The same for a hit on another monster of the group|
|`Aggro:WanderRadius`|`int`|`1500`|`false`|`1500`|How far, in units (100 a cell), a monster with no target strolls from the place where it was put: its steps stay inside this circle, and one that stands outside walks back in (a monster led away by a fight goes home as before). 0 is no limit: each step starts from where it stands and in time it drifts away (0 to 100000). Read at start|
|`MonsterSkills:Enabled`|`bool`|`true`|`false`|`false`|The monsters with a row, the classic bosses and those of `MonsterSkills:Monsters`, use their skills (`docs/design/monsters/monster-skills.md`). Off: no monster uses a skill. Read at start|
|`MonsterSkills:FallbackWarningSeconds`|`double`|`0.6`|`false`|`0.6`|For a row without `Hits`: seconds from the motion to the hit when the monster's motion file has no time|
|`MonsterSkills:FallbackCooldownSeconds`|`double`|`4`|`false`|`4`|Cooldown when the skill's row in `skilltable.txt` has no formula for it|
|`MonsterSkills:PushCooldownSeconds`|`double`|`1`|`false`|`1`|A player is pushed by a boss at most once in this many seconds (0 to 60)|
|`MonsterSkills:Monsters:<id>`|`object`|none|`false`|`{"Slot":0,"Hits":[{"DelaySeconds":0.9,"Distance":200,"Radius":250}],"ChancePercent":50,"CooldownSeconds":10}`|The row of one monster, by its id; it takes the place of the whole classic row. `Slot` (0 to 4) of the skill in the monster table; `Hits`, each with `DelaySeconds` (0 to 10), `Distance` ahead (0 to 2000, 100 a metre) and `Radius` (1 to 1000); `ChancePercent` at an attack that finds it ready (50; 0: never); `CooldownSeconds` (0: from `skilltable.txt`, else the fallback); `DamagePercent` of the melee attack for a skill the data has no row for (200); `WarningSeconds` added to every hit (0); `StunSeconds` of the main target (0); `PushUnits` (0); `Second`, a row for the monster's other skill|
|`RefusedAttacksToKick`|`int`|`10`|`false`|`20`|normal hits refused as out of reach by more than `AttackAbuseMargin` that close the connection, on the movement's abuse counter: each is worth 1/this of what closes it, and the counter loses a correction's worth every 10 s. Above `0`|
|`AttackAbuseMargin`|`int`|`500`|`false`|`300`|how far past the reach of a normal hit (300, or 115 % of a melee monster's range) a refused hit starts to count as abuse. Closer it is only dropped, as the original drops a hit on a far victim: a target that ran off while the client lags lands there. Cannot be negative|
|`ManaBurnPercent`|`int`|`100`|`false`|`50`|the mana burn bonus: when it fires, this percent of the damage of the hit is taken from the SP of a player. Our own choice. Cannot be negative|
|`MonsterEffectChancePercent`|`int`|`100`|`false`|`50`|percent of the monster table's chances (slow, poison, stun, critical, piercing, SP drain) a monster's plain hit has; at 100 the value of the table is the percent of the hits. Our own choice. 0: none. Between 0 and 1000|
|`MonsterHelpersPerFight`|`int`|`10`|`false`|`10`|the most helpers a monster with a summon number calls in one fight; only the first 3 for each life of the caller give experience, yang and items; 0 calls none (our choice)|
|`MonsterSpDrainPercent`|`int`|`0`|`false`|`100`|above 0, the plain hit of a monster with SP drain also takes this percent of its damage from the SP of the player. Our own addition, off by default. The other drain (each hit a player lands on such a monster costs him the table's value in SP) is always on. Cannot be negative|
|`MonsterStunRestSeconds`|`int`|`3`|`false`|`5`|after a monster's stun on a player ends, the seconds in which no monster (hit or skill) stuns him again, so a pack cannot hold him. Our own improvement, our choice. 0: off. Between 0 and 60|
|`StealOneIn`|`int`|`10`|`false`|`1`|the life and spirit steal bonuses work on one plain hit or shot in this many, each on its own draw (the classic's number); the value of the bonus is the share of the damage taken, not the chance. 1 steals on every hit. Read at login|
|`SkillStealChance`|`int`|`80`|`false`|`0`|a skill that gives life or spirit back on a plain hit (Enchanted Blade) works on this percent of the plain hits; its percent of the damage (of the victim's life, for spirit) comes to the player and the victim loses nothing. From 0 to 100. Read at login|
|`BerserkDamageTakenPercent`|`int`|`25`|`false`|`0`|percent more damage a player takes from plain hits and arrows while Berserk is on, at skill power factor 1 (`docs/design/combat/berserk-fear.md`). From 0 to 200, 0 is off. Read at login|
|`FearPercent`|`int`|`30`|`false`|`0`|Fear, at skill power factor 1: percent less damage of plain hits and arrows on its holder, and percent of the arrows that miss him, to at most 90 after the factor. From 0 to 80. 0 turns off all that the server adds to Fear, also that aggressive monsters of his level or lower do not start on him. Read at login|
|`KillRecoverPercent`|`int`|`10`|`false`|`5`|the life and spirit recovery bonuses of a kill: when one fires, this percent of the maximum comes back. Our own choice. Cannot be negative|
|`HitSpRecover`|`int`|`5`|`false`|`10`|the spirit recovery bonus when hit: the SP that comes back when it fires. Our own choice. Cannot be negative|
|`ReflectPercent`|`int`|`100`|`false`|`50`|the reflect bonuses (melee and curse): when one fires, this percent of the damage of the hit goes back to the attacker. Our own choice. Cannot be negative|
|`FastAttacksToKick`|`int`|`50`|`false`|`100`, `0`|hits dropped for want of a swing that close the connection, on the movement's abuse counter: each is worth 1/this of what closes it. 50, as the original's limit. `0`: never closes it, only logs a warning every 50 such hits, as the original's European locales|
|`HitBudgetSwings`|`int`|`5`|`false`|`8`, `0`|the budget of swings over all the plain hits and shots of a player (skills have their own). A swing is paid when the client opens it with its blow's move (a hit with no swing open opens one itself); the budget is filled by one for each honest interval (the average of the first three blows of the weapon, or the form's attack motion, at the attack speed the server knows) plus `HitBudgetMarginPercent`. A hit with no swing left is dropped and counts on the same score (`FastAttacksToKick`). 5 lets a line that stalls for 1.4 s deliver at the highest attack speed, 8 one that stalls for 2.3 s. `0`: no budget, no pace at all. 0 to 1000|
|`HitBudgetMarginPercent`|`int`|`15`|`false`|`25`|how much faster than the honest rate the budget fills, in percent. 0 to 1000|

The setting `SpeedHackLimitBonus` does not exist any more; a settings file that still has it starts as before and the value is ignored. The pace of the plain hits and shots is the budget of swings above.

### Chat

Section: `Game:Chat`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`KingdomLanguages`|`bool`|`true`|`false`|`false`|the classic rule of the kingdoms' languages: an ordinary line or a whisper from another kingdom is read only as far as the reader knows that language. Shouts, party and guild lines are not changed. `false`: everybody reads everything|
|`FloodLinesPerWindow`|`int`|`10`|`false`|`10`, `0`|the chat line (normal or shout) that makes this many in `WindowSeconds` is a flood: it and the next ones in the window are dropped, and `FloodAction` says what else happens. As the original's chat flood counter: 10 in 5 s, so 9 pass. Commands (`/stat st` and the others) do not count, as there. `0`: no limit|
|`WindowSeconds`|`int`|`5`|`false`|`5`, `1`|the window of `FloodLinesPerWindow`, the original's 5. Above `0`|
|`FloodAction`|`ChatFloodAction`|`Disconnect`|`false`|`Disconnect`, `Drop`|`Disconnect`: the flooding line closes the connection, as the original. `Drop`, the alternative that throws out nobody who types too fast: the lines are only dropped and count on the abuse counter (`DroppedMessagesToKick`)|
|`CommandsPerWindow`|`int`|`50`|`false`|`50`, `0`|chat commands (`/stat_val`, `/skillup`, `/cube ...`) a player may send in `WindowSeconds`; they do not count on `FloodLinesPerWindow`. Past it they are dropped silently and count on the movement's abuse counter as `DroppedMessagesToKick` says (a flood that goes on closes the connection). The default leaves room for the client's bursts (a click per stat point, the cube's info pages). Players in a permission group (GMs) have no limit. `0`: no limit|
|`DroppedMessagesToKick`|`int`|`100`|`false`|`50`|with `Drop` only: dropped lines count on the movement's abuse counter, with the refused moves and attacks; each is worth 1/this of what closes the connection, and the counter loses a correction's worth every 10 s. A flood that goes on (a bot) is closed, a few seconds of one is not. Above `0`|
|`ShoutCooldownSeconds`|`int`|`15`|`false`|`30`, `0`|seconds between two shouts of a player, as the original; one sooner is dropped with a text, before it takes any prism. `0`: none|
|`RemoteLinesPerSecond`|`int`|`200`|`false`|`1000`, `0`|a limit of lines received from another process each second (shouts and guild lines together), and of whispers, counted apart; over it they are dropped, with a warning in the log every 10 seconds at most. `0`: no limit|
|`ShoutMinLevel`|`int`|`15`|`false`|`3`, `0`|level a player needs to shout, as the original (15; 3 without a locale). Below, the original's message: "Precisas de ser nível 15 para poderes usar o Chamar." `0`: any level|
|`WhispersPerBurst`|`int`|`4`|`false`|`4`, `0`|whispers have their own counter, as the original's PMCounter, and do not count on `FloodLinesPerWindow`: a burst is whispers each less than `WhisperBurstSeconds` after the one before, and the one after this many is a flood (the original's 4: the 5th closes). A whisper to a name that is not online counts, one to oneself does not, as there. `0`: no limit|
|`WhisperBurstSeconds`|`int`|`1`|`false`|`1`, `2`|the gap after a whisper that ends its burst, the original's 1 s. Above `0`|
|`WhisperFloodAction`|`ChatFloodAction`|`Disconnect`|`false`|`Disconnect`, `Drop`|as `FloodAction`, for the whispers: `Disconnect` closes the connection at once, as the original; `Drop` only drops them and counts them on the abuse counter (`DroppedMessagesToKick`)|

### Name change

A character is marked to get a new name by the item below (used from the bag) or by a staff command. A marked character cannot
enter the game: the client asks the new name at the character screen (packet 106, answered by 107, or by the failure of a
create), at most 5 attempts a minute. The change ends every friendship of the character; guild and marriage stay.

|Key|Type|Default|Meaning|
|---|---|---|---|
|`Game:NameChange:Item`|`uint`|`71055`|The item that marks its user; `0` = none|
|`Game:NameChange:Days`|`int`|`15`|Days between two changes with the item, and for which the old name stays reserved; 0 to 3650, checked at the start|

### Friends

Section: `Game:Friends`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`MaxFriends`|`int`|`50`|`false`|`50`, `100`|friends one player may have. The list goes to the client in one packet of 4096 bytes, so about 150 names at most. A full list refuses new requests (the asker is told, the one asked is not questioned)|
|`RequestSeconds`|`int`|`60`|`false`|`60`|seconds a request waits for an answer. After it the asker reads that nobody answered, and a late answer is refused|
|`RequestsPerMinute`|`int`|`6`|`false`|`6`|requests one player may send in a minute, to anyone, whatever the answers: a player cannot flood another with questions|
|`MaxPendingPerTarget`|`int`|`3`|`false`|`3`|requests that wait for one player's answer at once; the next ones are dropped with no word to either, so nobody can fill another player's screen with questions|
|`RepeatSeconds`|`int`|`300`|`false`|`300`|seconds before a player may ask the same player again after a request that was not answered. The repeat is shown as sent and reaches nobody, so a few accounts cannot keep one player's waiting places full. An answer (yes or no) lifts it|
|`PresenceSeconds`|`int`|`60`|`false`|`60`|how long a player counts as online in the shared cache without being renewed; each core renews its players every third of it, and a core that dies leaves its players offline after this|

### Storage

Section: `Game:Storage`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`OpenFee`|`uint`|`500`|`false`|`500`, `0`|yang the account pays once, when its storage is first opened (taken with the row of the storage in one write unit). A player who cannot pay is told and pays nothing; every opening after the first is free. Storages that existed before the fee count as paid, and so does one that holds items (it gets its paid row with no charge). `0` makes it free (nothing is written on the first opening); above 1999999999 stops the start with the name of the key. If an operator raises it from 0 later: a storage that holds items opens free (it gets its paid row), an empty one pays once|
|`ReopenSeconds`|`int`|`10`|`false`|`10`, `0`|seconds between two openings of the storage by the same character, as the classic game; 0 to 3600. The player must also stay within about 10 m of the keeper|

### Restart

Section: `Game:Restart`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`HereSeconds`|`int`|`10`|`false`|`10`|seconds after a death before "restart here"|
|`TownSeconds`|`int`|`7`|`false`|`7`|seconds after a death before "restart in town"|
|`ProtectSeconds`|`int`|`5`|`false`|`5`|seconds after "restart here" in which no monster takes the player as its target|
|`AutoTownSeconds`|`int`|`180`|`false`|`180`, `0`|seconds after a death in which a player who has not chosen is restarted in town by himself, by the same path as the choice. `0` turns it off. Only for the standard rule: a dungeon or an arena copy, a match and a death that a guild war decided keep their own rules and waits|
|`EntryProtectSeconds`|`int`|`5`|`false`|`5`, `0`|seconds after a character enters the game during which no monster takes him as its target; his own hit or skill ends it. An entry into a dungeon copy counts; arena and war copies keep their own rules. `0` turns it off. Never saved|

### PrivateShops

Section: `Game:PrivateShops`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`RequiredItem`|`uint`|`50200`|`false`|`0`, `50200`|item a player must have in the bag to open a private shop; one of it is used up when the shop opens, and nothing is spent when the opening is refused. The default is the bundle of the classic game (50200, 40 slots): a general store must sell it, at 500 yang (the price another server's wiki gives; not confirmed for the classic game), or the operator gives it out. Without it on sale nobody can open a shop. A value that is not in the item table is warned at the start. `0` asks for none. A double-click on it has the client open its shop window; nothing is spent until the shop opens|
|`KeptItem`|`uint`|`71049`|`false`|`0`, `71049`|a second item that opens a shop and is not used up (the silk bundle of the classic game): carried, it takes the place of `RequiredItem`, and it remembers the prices of the character's last shops. `0`: none|
|`MoreKeptItems`|list of item numbers|empty (then `[72007, 72008, 72009]`)|`false`|`[12345]`|the other numbers of that item, each as `KeptItem`. A list replaces them. None works when `KeptItem` is `0`|
|`MinLevel`|`byte`|`0`|`false`|`0`, `15`|level from which a player may open a shop; `0` is any level, as the classic game|
|`SafeZoneOnly`|`bool`|`false`|`false`|`true`|`true`: a shop opens only in the safe zone of a village. `false` (the default): on any map, as the classic game (never in a match)|
|`BodyArmourOff`|`bool`|`true`|`false`|`false`|the body armour must be taken off to open a shop, as the classic game|
|`OpensPerMinute`|`int`|`6`|`false`|`6`|how many times a player may open a shop in a minute (closing counts as twice this)|
|`VisitsPerMinute`|`int`|`30`|`false`|`30`|how many shops a player may look into in a minute|

### Party

Section: `Game:Party`. The leader's call of a member: `docs/design/social/party-roles.md`.

|Key|Type|Default|Required|Example|Description|
|---|---|---|---|---|---|
|`CallFromLeadership`|`int`|`20`|`false`|`20`|The Leadership level from which the leader can call a member. 0 to 40|
|`CallAnswerSeconds`|`int`|`15`|`false`|`15`|Seconds the member has to answer the question. 1 to 120|
|`CallWaitSeconds`|`int`|`30`|`false`|`30`|Seconds a leader waits between two calls. 0 to 3600|
|`CallRetrySeconds`|`int`|`120`|`false`|`120`|Seconds before the same member is asked again after a "no" or no answer. 0 to 3600|
|`CallFightSeconds`|`int`|`10`|`false`|`10`|Seconds after a hit in which a player counts as in a fight and cannot call or be called. 0 to 300|
|`CallRadius`|`int`|`250`|`false`|`250`|How far from the leader the member is put, in game units; the first free place of 12 around him. 50 to 1000|

### Portals

Section: `Game:Portals`. How portals work: `docs/design/world/portals.md`. A portal whose destination is no good gives a warning at the start, with its map and point, and stays closed.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Radius`|`int`|`300`|`false`|`300`|how near to a portal a player has to walk for it to take him, in world units. 1 to 1000. Many arrivals of the usual data are 400 units from the portal back: with more than 300 a player starts inside it and has to walk out first|
|`FightSeconds`|`int`|`10`|`false`|`0`, `10`|seconds after a hit given or taken, of a player or a monster, in which no NPC takes a player to another place and he cannot open a trade (nor another with him) or a private shop. The portals do not ask it. 0 to 600|
|`WarpSeconds`|`int`|`5`|`false`|`5`|seconds a player has to be in the world before a portal or an NPC takes him to another map. 0 to 600|
|`GotoSeconds`|`int`|`1`|`false`|`1`|seconds between two portals inside one map. 0 to 600|
|`MinLevel:<map>`|`byte`|none|`false`|`30`|the lowest level that may travel to that map, by a portal or an NPC, for example `Game:Portals:MinLevel:metin2_map_n_snowm_01`. A name that no map has gives a warning at the start|

### Log out

Section: `Game:Logout`. The wait before a log out, a change of character or a quit: `docs/design/world/logout-wait.md`.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Seconds`|`int`|`3`|`false`|`0`, `3`|seconds counted before the player leaves. 0 is no wait. 0 to 600|
|`FightSeconds`|`int`|`10`|`false`|`10`|the wait of who gave or took a hit, an arrow or a skill in that many seconds before he asks. 0 to 600|
|`AfterWindowSeconds`|`int`|`10`|`false`|`10`, `0`|seconds after a trade, shop, storage, craft or upgrade window has closed in which the wait does not start. 0 to 600|

### Maps

A realm opens its maps one by one: the client may not have them all yet, or an event opens one.

|Name|Type|Default|Required|Example|Description|
|---|---|---|---|---|---|
|`Closed:<index>`|`string`|none|`false`|`Game:Maps:Closed:0=metin2_map_n_snowm_01`|a map that nobody but the staff enters. **Staff is any player with a permission group, whichever it is**: do not give a group to ordinary players (a group for a title or a colour, say) or they walk into closed maps. The lowest level that keeps the others out (`Game:Portals:MinLevel` of 255, say) does not hold the staff. A portal or a dungeon guide answers "This map is not open yet." and leaves the player where he is, a teleporter does not offer it, and nothing is taken. A character saved on one logs in where a new character of his kingdom starts. Every way in is refused (portal, NPC, quest, `Teleport` of a plugin), except the server's own: a copy of a map is entered, the exit of a copy that is on a closed map goes to the start of the kingdom, and the staff's `/tphere` brings a player to where the staff is. A name that no map has stops the start. Read at start: opening a map is a restart|

### Polymorph

|Key|Type|Default|Required|Example|Description|
|---|---|---|---|---|---|
|`Enabled`|`bool`|`true`|`false`|`Game:Polymorph:Enabled=true`|false: the balls do nothing and are not used up|
|`MarginAtLevel1`|`int`|`20`|`false`|`Game:Polymorph:MarginAtLevel1=20`|levels above his own that the monster of a ball may be at level 1; falls in a straight line to 0 at `NoMarginFromLevel`|
|`NoMarginFromLevel`|`int`|`70`|`false`|`Game:Polymorph:NoMarginFromLevel=70`|from this level on the monster may not be above his own level|
|`BaseSeconds`|`int`|`180`|`false`|`Game:Polymorph:BaseSeconds=180`|seconds of a form with no skill|
|`SecondsPerSkillLevel`|`int`|`15`|`false`|`Game:Polymorph:SecondsPerSkillLevel=15`|more seconds for each level of the Polymorph skill (0 to 40)|
|`BaseAttackPercent`|`int`|`10`|`false`|`Game:Polymorph:BaseAttackPercent=10`|percent the form adds to his own attack with no skill|
|`AttackPercentPerSkillLevel`|`int`|`1`|`false`|`Game:Polymorph:AttackPercentPerSkillLevel=1`|more percent for each level of the skill|

### Horse

The state of the horse (docs/design/characters/horse.md). The numbers are those of `docs/design/characters/horse-numbers.md`, section 1. Health and stamina are saved with the character and worked out from a time when read.

The test of the first horse is a quest, `quests/shipped/horse.quest`: the level, the monster, how many, the minutes, the price and the hours of the wait stand there and no longer here (`FirstLevel`, `FirstTestMonster`, `FirstTestKills`, `FirstTestMinutes`, `FirstPrice` and `SealHours` are not read, and the start says so when one is set). To change them, copy the file to `quests/horse.quest` and change the copy ([Writing a quest](../guides/writing-quests.md)). A realm that gave the Stable Boy another number (`StableBoyVnum`) writes it there too. In `Game:Quests:Off`, `horse` is this test, `horse_training` the levels 2 to 21 and `stable` is the ticket and the revival.

The levels after the first are a quest too, `quests/shipped/horse_training.quest`: the big tests of the levels 11 and 21, with their monsters, minutes, prices and the medal (`MedalItem` is not read any more, and the start says so when it is set). The rides and hunts of the other levels are the realm's own: [Training the horse](../guides/horse-training.md).

|Name|Type|Default|Required|Example|Description|
|---|---|---|---|---|---|
|`HealthHours`|`int`|`6`|`false`|`Game:Horse:HealthHours=6`|hours with the horse outside for each point of health lost (3 + level points at the most)|
|`SpeedPercent`|`int`|`260`|`false`|`Game:Horse:SpeedPercent=260`|the speed in the saddle as a percent of the speed on foot; the movement check allows exactly that while he rides|
|`ToggleSeconds`|`int`|`2`|`false`|`Game:Horse:ToggleSeconds=2`|seconds between getting on and getting off, in either order|
|`CallPauseSeconds`|`int`|`3`|`false`|`Game:Horse:CallPauseSeconds=3`|seconds after a call that succeeded before the seal calls again|
|`MountAfterPvpHitSeconds`|`int`|`0`|`false`|`Game:Horse:MountAfterPvpHitSeconds=0`|seconds after a hit given to or taken from a player in which mounting is refused; 0 allows it at once|
|`StableBoyVnum`|`uint`|`20349`|`false`|`Game:Horse:StableBoyVnum=20349`|the NPC that hires a horse for a ticket|
|`TicketMinLevel`|`int`|`10`|`false`|`Game:Horse:TicketMinLevel=10`|the lowest level that may hire one|
|`TicketPrice`|`int`|`2000`|`false`|`Game:Horse:TicketPrice=2000`|yang for one ticket|
|`TicketSeconds`|`int`|`600`|`false`|`Game:Horse:TicketSeconds=600`|seconds a ticket lasts from the hire|
|`NameItem`|`uint`|`39034`|`false`|`Game:Horse:NameItem=39034`|the item that names the horse (Horse Sugar); a number that is not in the item table is logged at the start|
|`NameDays`|`int`|`30`|`false`|`Game:Horse:NameDays=30`|real days a name lasts, 1 to 365; a new name costs another item and starts them again|
|`ManualItem`|`uint`|`50060`|`false`|`Game:Horse:ManualItem=50060`|the Horse Riding Manual the military horse brings with the big test of the level 21|
|`ManualMinLevel`|`int`|`50`|`false`|`Game:Horse:ManualMinLevel=50`|the rider's level to read the manual (our choice)|
|`ManualChance`|`int`|`50`|`false`|`Game:Horse:ManualChance=50`|percent chance that a read gives 1 riding point (our choice)|
|`ManualWaitMinHours`|`int`|`18`|`false`|`Game:Horse:ManualWaitMinHours=18`|the shortest wait after a read that gave a point, in hours (our choice)|
|`ManualWaitMaxHours`|`int`|`30`|`false`|`Game:Horse:ManualWaitMaxHours=30`|the longest wait, in hours (our choice)|
|`ManualMaxPoints`|`int`|`20`|`false`|`Game:Horse:ManualMaxPoints=20`|a manual is refused while this many riding points are unspent (our choice)|
|`StepGraceMs`|`int`|`500`|`false`|`Game:Horse:StepGraceMs=500`|milliseconds after getting off in which the step under way still counts at the speed of the saddle|
|`RestPercent`|`int`|`50`|`false`|`Game:Horse:RestPercent=50`|the pace stamina is given back as a percent of the pace it is spent|
|`BeginnerMinutes`, `BeginnerStep`|`int`|`24`, `4`|`false`|`Game:Horse:BeginnerMinutes=24`|minutes of riding from a full bar to none at level 1 and the minutes more for each level after it|
|`WarMinutes`, `WarStep`|`int`|`180`, `45`|`false`|`Game:Horse:WarMinutes=180`|the same from level 11|
|`MilitaryMinutes`, `MilitaryStep`|`int`|`720`, `50`|`false`|`Game:Horse:MilitaryMinutes=720`|the same from level 21|

### Channels

Section: `Game:Channels` (a list). A realm with one channel writes nothing: the process is channel 1 and everything works as before. With
several, each process runs one channel (`Hosting:ChannelId`), and every process of the realm reads the same list.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Id`|`int`||`true`|`1`|1 to 99, not repeated. The client is told this number when it enters the game|
|`Name`|`string`||`true`|`CH1`|1 to 32 characters; the management status shows it|
|`Host`|`string`||`false`|`play.example.com`|where the client reaches the channel; `pallasite-manifest channels` writes it in the realm list and so in the manifest|
|`Port`|`int`|`0`|`false`|`13002`|the entry of the channel: where the clients come in. A channel of several cores shares one `Hosting:ChannelId`, and only one listens here; the others start and say so in the log. The server warns, 30 seconds after the start, if no core of the channel has registered a map on this port|
|`MaxPlayers`|`int`|`500`|`false`|`500`|players at which the channel says it is full (the list of `/channel` says so, and only staff may still change to it)|
|`BusyPercent`|`int`|`70`|`false`|`70`|percent of `MaxPlayers` at which it says it is busy|

`Game:ChangeChannelInGame` (`bool`, default `false`): `/channel` shows the channels and `/channel 2` changes to one without a logout. Off, as in
the classic game, there is no such command: a player logs out and picks another channel. The rules are in `docs/design/world/channels.md`.

While the list has more than one channel each process writes `ch<id>:state:<address>`, its number of players, every 2 seconds with a life of
15 seconds: no key, a closed channel.

Each channel keeps its own keys in the shared cache: `ch<id>:maps:<map>` and the topic `ch<id>:maps`, so two channels on one cache do not
overwrite each other's maps. Channel 1 also writes and reads the old `maps:<map>` and `maps`, so a process of the version before channels
and one after can run together while a realm is upgraded; `Hosting:LegacyMapKeys` `false` turns that off, once every process runs this version.
A process also claims each map it holds as `ch<id>:owner:<map>`: a second process of the channel that holds the same map stops at the start (a crashed one frees it in 30 s).
**One cache for one realm, with a password:** whoever can write in it decides where the clients are sent. What the whole realm shares (accounts, friends, guilds, the shout) is not prefixed.

### Dungeons

Section: `Game:Dungeons`

A dungeon is a file `dungeons/<id>.json` of the data folder. A fault in a file (unreadable, over the size, a second file with the id or the guard of another, more than 200 files, unknown fields, a world check that fails) stops the start, with every fault in one message. Only `"enabled": false` switches a dungeon off (the file is checked in full all the same): nobody is sent in, but the prize that waits is still given and a player saved inside still comes out.
`Pallasite.Game --check-dungeons <file|folder>` prints every fault as a JSON array (`file`, `pointer`, `code`, `severity`, `message`) without starting the server, and exits 1 when there is an error. The limits are the realm's: `--settings <file>` (default `appsettings.json` of the folder it runs from), section `Game:Dungeons:Limits`.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`MaxCopies`|`int`|`30`|`false`|`30`|copies of a map for dungeons that may exist at once in this process (the arena has `MaxArenaCopies`); at the limit no copy is made. `0` allows none (`docs/design/dungeons/instances.md`)|
|`MaxArenaCopies`|`int`|`10`|`false`|`10`|copies for the arena at once, apart from `MaxCopies`: a full arena never takes the room of a dungeon, nor the other way. 0 to 500|
|`Limits:MaxYang`|`uint`|`100000`|`false`|`100000`|most yang a dungeon file's prize may give; a prize over a limit is the error `over_limit` and stops the start|
|`Limits:MaxExperience`|`uint`|`1000000`|`false`|`1000000`|most experience of a dungeon prize|
|`Limits:MaxItemCount`|`int`|`20`|`false`|`20`|most of one item in a prize|
|`Limits:MaxItemsPerPrize`|`int`|`10`|`false`|`10`|most items in a prize|
|`Limits:ItemsNeverGiven`|`uint[]`|`[]`|`false`|`[50001]`|items a dungeon file can never give, added to the built-in ones (the seals 50051 to 50053)|
|`NoActCloseSeconds`|`int`|`600`|`false`|`600`|a dungeon with a phase under way where no character dealt damage, healed or blessed a member for this long closes (told 2 minutes before). `0` turns it off, otherwise 30 to 86400|
|`ClaimTries`|`int`|`3`|`false`|`3`|how many times the server tries by itself to give a prize that waits; after that a line of error is logged and the guard gives it. 1 to 20|
|`IdleSeconds`|`int`|`300`|`false`|`300`|seconds a copy with no player (and no place, see below) lives before it closes by itself. 10 to 86400|
|`AbsentSeconds`|`int`|`180`|`false`|`180`|seconds a character that is not in the world on its copy (lost connection, or on its way in) keeps its place there. 10 to 86400; a dungeon file may say its own (`absentSeconds`, 30 to 1800)|
|`EntryEverySeconds`|`int`|`20`|`false`|`20`|seconds between two copies made by the same account at the guard of a dungeon. 0 to 3600|
|`MaxWaitingPerOwner`|`int`|`1`|`false`|`1`|copies of one owner (a party) that no player has entered yet; a new one is refused until one of them has its first player. 1 to 10|
|`EmptySeconds`|`int`|`15`|`false`|`15`|seconds a copy made for a dungeon lives with no player and no place (everybody left, or never arrived), instead of `IdleSeconds`. 1 to 3600|
|`MaxLivePerAccount`|`int`|`2`|`false`|`2`|dungeon copies one account may have open at once, whoever came in (a party or alone). 1 to 10|
|`MaxLivePerAddress`|`int`|`10`|`false`|`10`|dungeon copies all the accounts of one address may have open at once; staff are not counted. 0 (no limit) to 500|
|`PhaseWorkPercent`|`int`|`1`|`false`|`1`|the share, in percent, of the life of the monsters of a phase that a character's work must reach to have taken part (`docs/design/dungeons/instances.md`). 0 to 100|
|`MaxMonstersAtOnce`|`int`|`60`|`false`|`60`|monsters that one step of a dungeon phase may put at once, groups counted. 1 to 1500: raise it only after measuring the server's tick with that number|
|`MaxMonstersOfCopies`|`int`|`6000`|`false`|`6000`|monsters that the dungeon copies of the server are held to together: a running copy counts with what lives in it, never less than half of its own number at once, and a new one, counted whole, that would pass this is refused at the entry. Copies that fill a floor at once can pass it. A dungeon file whose own number passes it stops the start. Who raises `monstersAtOnce` in a file looks at `MaxLivePerAccount` and `MaxLivePerAddress` too: they say how many copies of that size one account or address holds. 1 to 1000000|
|`PhaseActs`|`int`|`5`|`false`|`5`|the acts a character must have in a phase besides that share (a blow that did damage, a blow taken from a monster, a healing that gave life back). Two casts on members are enough alone. 0 to 100|
|`WonSeconds`|`int`|`60`|`false`|`60`|seconds between the win of a dungeon and the moment everybody still inside is sent to the exit. 1 to 600|
|`PrizeWaitSeconds`|`int`|`120`|`false`|`120`|seconds after a win during which a character that was logged out (its place still open) gets its dungeon prize when it comes back; never shorter than the time of a place of that dungeon, and never above 1800 whatever `AbsentSeconds` is. 0 to 600|
|`PrizeActPercent`|`int`|`50`|`false`|`50`|percent of the phases that ran while a character was inside in which he must have acted (damage dealt, a heal or a blessing given), at least one, to have the prize and the experience of the win. 0 to 100|
|`DayStart`|`string`|`06:00`|`false`|`06:00`|`HH:mm` on the clock of `TimeZone`: the day of the prizes of the dungeons changes then (a prize counts for each character and day)|
|`TimeZone`|`string`|`Europe/Lisbon`|`false`|`Europe/Lisbon`|the time zone of the system for the day of the prizes; also on the days the clock changes the day changes at `DayStart` of the wall clock|
|`FightSeconds`|`int`|`10`|`false`|`10`|seconds after the last hit given or taken in which a character cannot leave a copy by its own will (the guard, `/leave_copy`); the dead may. `0` turns the wait off. 0 to 300|
|`ConsentSeconds`|`int`|`20`|`false`|`20`|seconds the members of a party have to answer "Enter" when the leader opens a dungeon entrance (5 to 60). `0`: nobody is asked, the party goes in at once|
|`RefusalWaitSeconds`|`int`|`30`|`false`|`30`|seconds a leader waits to ask again after a member refused. 0 to 600|

`MaxCopies` is 0 to 500. A value out of these bounds stops the start with the name of the key.

### NewCharacter

What a character is given when it is created. It is written in the same transaction as the character: either both exist or neither does.

|Key|Type|Default|Notes|
|---|---|---|---|
|`Enabled`|`bool`|`false`|`false`: a new character starts with nothing. The `appsettings.json` of the game server and of `Single` turn it on with the classic kit|
|`Gold`|`uint`|`0`|yang at the start, up to 2000000000. Yang can be traded, so it is the one thing an alternative account can hand to a main one: keep it small|
|`StatusPoints`, `SkillPoints`|`byte`|`0`|points to spend at level 1|
|`Items:<Class>:<n>`|list|the classic kit|`Class` is `Warrior`, `Assassin`, `Sura` or `Shaman`. An item has `Vnum`, `Count` (1 to 200) a `Bound` (true: the item is bound to the character and cannot be traded, dropped, sold, stored, put in a shop or on the market; the shipped potions are) and, to start worn, a `Slot` (`WEAPON`, `BODY`, ...; a worn item has a count of 1, and two items cannot share a slot). A class that is not listed, or has an empty list, gets nothing. At most 20 items a class. The configuration merges lists by index across files, so a realm that overrides a class in a second file must write the whole list of that class|

The shipped kit is the first weapon and the first body armour of each class, worn (the shaman's is the fan). Each class also gets 20 small red potions (`27001`) in the bag, written with the character: once per character, never again at a login or a relog. A vnum that the item table does not have is skipped and logged when the character is made. A worn item has to fit its place by the rules of the game (the place, level 1 and the stats of the class); if not it goes into the bag with a line in the log, and a count above 1 on an item that does not stack is written as 1, also with a line. The character list shows the worn armour from the start. The level 1 stats are the class's own and do not change.

Starting gear can be sold to a shop and given away unless its item flags say otherwise (the first sword and armours do not forbid either). A farm of accounts gains the sale price of one weapon and one armour per character, and four characters per account is the limit. To close that, give the items in the table the `GIVE` and `SELL` flags, or turn `Enabled` off.

### Respawn

Section: `Game:Respawn` (`docs/design/monsters/dynamic-respawn.md`)

**Updating a server:** the classic clock is now on by default, and the dynamic respawn is ignored while it is (one warning at start). A server that wants a group back only when all of it is dead, or uses `Dynamic`, sets `Game:Respawn:Classic` to `false`.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Dynamic`|`bool`|`false`|`false`|`true`|monsters come back sooner when few of the map's stand. Off: the times of the spawn point files, to the millisecond|
|`MinFactor`|`double`|`0.3333`|`false`|`0.5`|the lowest share of a spawn point's time a monster takes to come back. 0.1 to 1 (nothing under a tenth: the rate would be ten times as fast)|
|`Classic`|`bool`|`true`|`false`|`false`|the classic respawn: each place with a time fires every `time` seconds of its data, counted from its own start, and fills what is missing. A group is missing once the body of the leader it came with is gone, whatever is left of its followers. The dynamic respawn is ignored then (one warning at start). A dungeon's copies keep their own rules. Off: a group comes back when all of it is dead|
|`MaxLeaderlessGroups`|`int`|`0`|`false`|`2`|with `Classic`: a place does not fill while the monsters left there without a leader number this many of its largest groups or more. `0`: no such limit. As a technical protection a place never keeps more than 10 of its largest groups without a leader (`RespawnOptions.LeaderlessCeiling`)|
|`SpreadClocks`|`bool`|`false`|`false`|`true`|with `Classic`. Off: every place's clock starts within 16 s of the start of the map, so the places fire in step. On: the first turn of each place is a random moment of its own time, so the map fills evenly|
|`DynamicMaps`|`object`|`{}`|`false`|`{ "metin2_map_a1": { "Enabled": false } }`|by map name: `Enabled` switches it on or off for that map, `MinFactor` gives it another floor. A value that is left out follows the general one|

A `MinFactor` out of bounds, or a map entry without a name, stops the start with the name of the key. A name that is no map of this server is warned at the start. The settings are read when the maps are made, at the start.

### Guild

Section: `Game:Guild`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`WithdrawDelayDays`|`int`|`1`|`false`|`1`|days a player cannot join or found a guild after leaving one|
|`MembershipCommandSeconds`|`int`|`2`|`false`|`2`|seconds a player waits between two leave, expel or rank commands of the guild window|
|`DisbandDelayDays`|`int`|`1`|`false`|`1`|days a player cannot join or found a guild after disbanding one|
|`CreateMinLevel`|`byte`|`40`|`false`|`40`|lowest level that can found a guild|
|`CreateFee`|`uint`|`200000`|`false`|`200000`|yang the founder pays at the guild manager|
|`MaxMoney`|`uint`|`2000000000`|`false`|`500000000`|the most yang a guild keeps (1 to 2147483647); a deposit above it is refused whole|
|`MoneyWarningYang`|`uint`|`100000000`|`false`|`50000000`|when what was taken from a guild in 24 hours reaches this, the staff are told once and it is logged; nothing is stopped. 0: no warnings|
|`ManagerNpcs`|`uint[]`|`11000, 11002, 11004`|`false`||the NPCs that found and disband guilds|
|`NameWindowSeconds`|`int`|`120`|`false`|`120`|seconds the client's name window may stay open|
|`WarMinMembers`|`int`|`8`|`false`|`8`|members a guild needs to declare, accept and start a guild war (`docs/design/guilds/guild-wars.md`)|
|`WarSeconds`|`int`|`1800`|`false`|`1800`|seconds a war runs; the guild with more points wins|
|`WarStartSeconds`|`int`|`60`|`false`|`60`|seconds between the accept and the start of a war, so both guilds can gather|
|`DeclarationMinutes`|`int`|`5`|`false`|`5`|minutes a declaration waits for the answer before it runs out|
|`DeclareCooldownMinutes`|`int`|`10`|`false`|`10`|minutes before the same two guilds can declare again after a refusal, a run-out or the end of a war|
|`LadderStart`|`int`|`1000`|`false`|`1000`|ladder points of a new guild; a guild with none cannot fight a war|
|`SkillSeconds`|`int[]`|`300, 300, 180, 180, 180, 180`|`false`|`300, 300, 180, 180, 180, 180`|seconds each guild skill lasts, in the order Blood, Benediction, Holy Armour, Acceleration, Wrath, Casting Aid; a number that is missing or 0 uses the default|
|`SkillCommandSeconds`|`int`|`1`|`false`|`1`|seconds a player waits between two requests about the guild skills (raise, cast, refill), granted or refused|
|`DonationCommandSeconds`|`int`|`1`|`false`|`1`|seconds a player waits between two donations of experience to the guild, and between two changes of the guild's money|
|`SkillWaitSeconds`|`int[]`|`600, 600, 480, 480, 480, 480`|`false`|`600, 600, 480, 480, 480, 480`|seconds before the guild can cast the same skill again (one wait for the whole guild, on every channel); same order|
|`LadderRepeatHours`|`int`|`12`|`false`|`12`|hours in which a repeat war of the same two guilds gives the winner half the ladder gain|
|`LadderMinKills`|`int`|`5`|`false`|`5`|kills of different victims the winning guild needs in a war for the ladder to move (the war counts as won either way)|
|`RepeatKillMinutes`|`int`|`5`|`false`|`5`|minutes in which a victim killed again by the same guild gives half the points, then none|
|`WarMaxAsked`|`int`|`3`|`false`|`3`|guilds that can ask one guild for a war at the same time|
|`WarCommandSeconds`|`int`|`3`|`false`|`3`|seconds a player waits between two `/war` or `/nowar` commands|

### Quests

Section: `Game:Quests`

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Game:Quests:RefuseBadTexts`|`bool`|`false`|`false`|`true`|A quest text that breaks the limits of the writing guide stops the start. On in the development executable|
|`Game:Quests:Off`|`string[]`|`[]`|`false`|`["sino_01"]`|Ids of quests this realm turns off, for a realm where their NPC numbers mean something else. Logged at the start; an id that no quest has is a warning|
|`Game:Quests:Limits:MaxYang`|`uint`|`100000`|`false`|`100000`|The most yang one reward of a quest may give. In a quest that begins with an item and `repeats`, what a shop pays for the items of the prize counts too. A script over a limit stops the start, with its line and the limit|
|`Game:Quests:Limits:MaxItemCount`|`int`|`200`|`false`|`200`|The most of one item in one reward (or one `drop`) of a quest. 200 is one full stack of ammunition, so a reward of one stack is possible and never more. It also holds what a goal asks: a `bring` goal above one stack is handed over in several goes, so raise this for it (tested up to 5,000; a script takes up to 10,000)|
|`Game:Quests:Limits:MaxDropPercent`|`int`|`100`|`false`|`25`|The highest chance, in percent, of a `drop` of a quest|
|`Game:Quests:Limits:MaxDropPercentWithoutBring`|`int`|`25`|`false`|`10`|The same for a drop that no hand-over (`bring`, `hand`) of its step asks for|
|`Game:Quests:Limits:MaxDropsPerStep`|`int`|`4`|`false`|`4`|The most `drops` entries on one step of a quest from a file|
|`Game:Quests:Limits:MaxExperience`|`uint`|`1000000`|`false`|`1000000`|The most experience one reward of a quest from a file may give. An amount above it is a fault; a part of what the player misses, or of what a level needs, is paid up to it|
|`Game:Quests:Limits:MaxYangRepeating`|`uint?`|as `MaxYang`|`false`|`500000`|`MaxYang` for a reward of a quest that comes again (`daily`, `repeats`, `each time`). The limit of a day, `MaxYangDaily`, still holds|
|`Game:Quests:Limits:MaxExperienceRepeating`|`uint?`|as `MaxExperience`|`false`|`200000`|`MaxExperience` for a reward of a quest that comes again (`daily`, `repeats`, `each time`)|
|`Game:Quests:Limits:MaxExperiencePercent`|`int`|`50`|`false`|`50`|The highest part, in percent, of the missing experience, or of a level's, in one reward of a quest from a file (a file holds 1 to 50)|
|`Game:Quests:Limits:MaxExperiencePercentDaily`|`int`|`10`|`false`|`10`|The same for one round of a daily quest, or of one that is once `each time`, all its payments together. In a period shorter than a day an `each time` round has only the part of it that the period is of a day|
|`Game:Quests:Limits:MaxYangDaily`|`uint`|`20000`|`false`|`20000`|The most yang one round of a daily quest from a file, or of one that is once `each time`, may give, all its payments together, with what a shop pays for their items. In a period shorter than a day an `each time` round has only the part of it that the period is of a day|
|`Game:Quests:Limits:LastingBonuses`|`map of string to int`|`{}`|`false`|`{ "life": 1000, "attack_speed": 5 }`|The bonuses that scripts may give for good (`bonus life 100`), by their names in [the language](../guides/writing-quests.md), each with the most that all the scripts of the realm give together, 1 to 100000. A bonus that is not named here is a fault and stops the start. Taking a name away later stops the start too, until the script no longer gives it|
|`Game:Quests:Limits:TimedBonuses`|`map of string to int`|`{}`|`false`|`{ "attack": 50 }`|The bonuses a quest prize may give for a time (`boost attack 50 for 30 minutes`), each with the most of it in one prize. The names are those of `LastingBonuses`. Empty, as it comes, no script gives one|
|`Game:Quests:Limits:ItemsNeverGiven`|`uint[]`|`[]`|`false`|`[1234]`|Items no quest from a file gives, besides the built-in minimum (an item with no type: money is yang). The realm may add, never take away|
|`Game:Quests:Limits:NpcsNeverUsed`|`uint[]`|`[]`|`false`|`[20001]`|NPCs no quest from a file uses, besides the built-in minimum (the teleporters and the guards of the dungeons). The realm may add, never take away|
|`Game:Quests:Limits:MaxItemsPerReward`|`int`|`6`|`false`|`6`|The most items in one reward of a quest from a file|
|`Game:Quests:Places`|`map of string to place`|`{}`|`false`|`{ "old_mill": { "Map": "metin2_map_a1", "X": 470000, "Y": 962500, "Radius": 600 } }`|The places that scripts name (`place mill = "old_mill"`): the name of the map, the middle in the world's coordinates, and how near counts as arrived (100 to 5000). `place gate = "gate_{kingdom}"` needs `gate_shinsoo`, `gate_chunjo` and `gate_jinno`. A script that names a place that is not here stops the start; one that ships with the server is left out|
|`Game:Quests:DailyResetTime`|`string`|`06:00`|`false`|`06:00`|The time of day the daily quests open again, hours and minutes in `DailyResetZone`. A quest saves the number of the quest day (`Today`) and is open when it differs; a clock set forward or back, and the summer time, change the answer at once|
|`Game:Quests:DailyResetZone`|`string`|`Europe/Lisbon`|`false`|`Europe/Lisbon`|The time zone of `DailyResetTime`, a name of the system's list|
|`Game:Quests:SameMonster`|`map of uint to uint`|`{}`|`false`|`{ "171": 101 }`|Monsters that look the same: the key is the second kind, the value the first. For every quest a kill of either counts as the first kind, and either drops what a quest drops. A quest names the first kind only. The eight pairs of the first quests (171 to 101, 172 to 102, 173 to 103, 174 to 104, 175 to 105, 176 to 106, 177 to 107, 179 to 109) ship in the appsettings of `Game` and `Single`; with nothing configured no id changes. The server does not start with a monster paired with itself, or with a chain (the first kind of one pair as the second kind of another)|

### Marriage

Section: `Game:Marriage`. The rules are in [docs/design/social/marriage.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/social/marriage.md).

Off by nothing: with no Old Lady (`OldLadyNpcs`), no guardian (`GuardianNpcs`) and no rings (`EngagementRing`, `WeddingRing` = 0) in the operator's data, nothing changes for anyone. No NPC offers marriage, no item does anything, and no row is ever written.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Game:Marriage:Enabled`|`bool`|`true`|`false`|`true`|false: the Old Lady and the guardian say marriage is closed|
|`Game:Marriage:MinLevel`|`int`|`25`|`false`|`25`|least level of each of the two|
|`Game:Marriage:MaxLevelGap`|`int`|`15`|`false`|`15`|most levels between the two|
|`Game:Marriage:RequireSameKingdom`|`bool`|`true`|`false`|`true`|the two must be of one kingdom|
|`Game:Marriage:RequireOppositeSex`|`bool`|`false`|`false`|`false`|our choice: any two may marry; true asks one of each sex|
|`Game:Marriage:EngageYang`|`long`|`1000000`|`false`|`1000000`|yang the one who asks pays to be engaged|
|`Game:Marriage:DivorceTogetherYang`|`long`|`500000`|`false`|`500000`|yang each pays to divorce together|
|`Game:Marriage:DivorceAloneYang`|`long`|`1000000`|`false`|`1000000`|yang the one who asks pays to divorce alone|
|`Game:Marriage:DivorceAfterHours`|`int`|`24`|`false`|`24`|hours after the wedding (or, for a pair that never married, after the engagement) before a divorce|
|`Game:Marriage:RangeMeters`|`int`|`10`|`false`|`10`|how near the NPC (and the partner) each must stand|
|`Game:Marriage:AnswerSeconds`|`int`|`30`|`false`|`30`|seconds the partner has to answer|
|`Game:Marriage:AskPauseSeconds`|`int`|`10`|`false`|`10`|seconds between two questions of the Old Lady to the same player; 0 to 600|
|`Game:Marriage:CeremonySeconds`|`int`|`3600`|`false`|`3600`|our choice, for safety: seconds a wedding hall stays open; at the end a pair that did not marry loses the engagement|
|`Game:Marriage:WeddingMap`|`string`|`""`|`false`|`""`|map copied for each wedding; empty: weddings are closed and engaging still works|
|`Game:Marriage:WeddingEntryFirst`, `WeddingEntrySecond`|`{X, Y}`|`0, 0`|`false`|`{"X": 600, "Y": 600}`|where each of the two comes in, in meters from the corner of the wedding map|
|`Game:Marriage:PlannerSpot`|`{X, Y}`|`0, 0`|`false`|`{"X": 601, "Y": 602}`|where the Wedding Planner stands|
|`Game:Marriage:PlannerNpc`|`uint`|`0`|`false`|`0`|vnum of the Wedding Planner, put in each hall; needed with a wedding map|
|`Game:Marriage:MaxWeddings`|`int`|`5`|`false`|`5`|our choice: the most weddings open at once; 1 to 100|
|`Game:Marriage:WeddingMusic`|`string`|empty|`false`|`wedding.mp3`|the client's file of the wedding march, at most 64 letters, digits, `_`, `-` or `.`; empty: the Planner offers no music|
|`Game:Marriage:MaxGuests`|`int`|`50`|`false`|`50`|our choice: the most guests in one wedding hall; 0 to 200|
|`Game:Marriage:GuestLevel`|`int`|`10`|`false`|`10`|below it a guest only watches: no emotions, no gift; 0 to 250; no public source|
|`Game:Marriage:GuestGift`|`uint`|`27002`|`false`|`27002`|the item a guest who saw the vows gets at the end; 0 for none; no public source|
|`Game:Marriage:GuestGiftCount`|`int`|`5`|`false`|`5`|how many of it; 0 to 200; no public source|
|`Game:Marriage:EmptyHallSeconds`|`int`|`120`|`false`|`120`|our choice: a hall nobody is in for this long closes and the pair stays engaged; 10 to 86400|
|`Game:Marriage:EmptyHallPauseSeconds`|`int`|`300`|`false`|`300`|our choice: how long a pair whose hall stood empty waits before it opens another; 0 to 86400|
|`Game:Marriage:RefundOnLostCeremony`|`bool`|`true`|`false`|`true`|our choice: a lost ceremony gives the yang and the rings back|
|`Game:Marriage:EngagementRing`|`uint`|`0`|`false`|`0`|item each gives at the Old Lady; 0 closes engaging|
|`Game:Marriage:WeddingRing`|`uint`|`0`|`false`|`0`|item each gets in return, used from the bag to go to the partner; 0 closes engaging|
|`Game:Marriage:LoversAmulet`|`uint`|`71145`|`false`|`71145`|the amulet of the lovers' items whose putting on is shown; 0 for none|
|`Game:Marriage:OldLadyNpcs`|`uint[]`|`[]`|`false`|`[]`|vnums of the Old Lady NPCs where couples engage; empty: nobody to engage at|
|`Game:Marriage:GuardianNpcs`|`uint[]`|`[]`|`false`|`[]`|vnums of the village guardian NPCs where a pair divorces and a leftover Wedding Ring is handed in; empty: nobody to divorce at|
|`Game:Marriage:RingMpPercent`|`int`|`30`|`false`|`30`|percent of his maximum MP a use of the Wedding Ring costs, taken only when the use is allowed|
|`Game:Marriage:RingRefusedMaps`|`string[]`|`[]`|`false`|`[]`|maps where the Wedding Ring cannot be used nor used to arrive; a copy of a map always refuses|
|`Game:Marriage:RingLevelMaps`|`map: level`|`{}`|`false`|`{}`|maps that need that level to arrive at with the Wedding Ring|
|`Game:Marriage:Outfits`|`uint[]`|`[]`|`false`|`[]`|each of the two wears one of these items to be engaged; empty asks for none|
|`Game:Marriage:LovePointsPerDay`|`int`|`1`|`false`|`1`|love points a day since the engagement, twice with the Feather of Lovers; 0 to 50|
|`Game:Marriage:LoveExperienceFactor`|`int`|`1500`|`false`|`1500`|our number: one love point from fighting takes this much experience times the square of the level of the one who gained it (half with the feather); 1 to 1000000000|
|`Game:Marriage:LoveCap`|`int`|`30`|`false`|`30`|the most the days, and the most the fighting, each add to the love points; 0 to 40|
|`Game:Marriage:LoveFeatherCap`|`int`|`40`|`false`|`40`|the same two limits while the feather counts; 0 to 40|
|`Game:Marriage:LoveFightPointsPerDay`|`int`|`0`|`false`|`0`|the most love points fighting adds on one day (UTC); 0: no limit, as the public pages name none; 0 to 50|
|`Game:Marriage:LovePartnerActiveSeconds`|`int`|`0`|`false`|`0`|our choice, off by default: fighting points also need the partner to have dealt or taken a monster's hit in these last seconds; 0 to 3600|
|`Game:Marriage:LoveSideBySide`|`bool`|`false`|`false`|`false`|our choice, off by default: the partner's items and the fighting points also need the two within the distance at which a party shares experience; off, the same map is enough|
|`Game:Marriage:Tiers:<name>`|`int[4]`|see [marriage.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/social/marriage.md)|`false`|`[4,5,6,8]`|what a lovers' item gives at 50, 65, 80 and 100 love points; names `Pierce`, `Critical`, `Experience`, `Guard` (to 99), `Attack`, `Defence`|

### Guild land

Section: `Game:GuildLand` ([design](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/guilds/guild-land.md))

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`IdleDays`|`int`|`90`|`false`|`30`|days the realm is up with no member entering the game after which a guild loses its plot and the buildings on it, from `0` (never) to `3650`|
|`MaxDecorations`|`int`|`60`|`false`|`100`|the most buildings with no group (stones, trees) on one plot, from `0` to `500`|
|`AlchemistChangeYang`|`uint`|`3000000`|`false`|`1000000`|yang the Guild's owner pays to change the ore of its alchemist|

## The quiz event

Section: `Game:Quiz` ([design](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/events/quiz-event.md)). Staff lead it with `/quiz open`, `close` (the entry), `question`, `skip`, `prize <item> <count>`, `confirm`, `end` (home after 5 s), `stop` (at once) and `status`. With `Enabled` the server reads and checks the ground and `quiz.json`
(data folder; example in `content/quiz.example.json`) and does not start with a mistake in them.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Enabled`|`bool`|`false`|`false`|`true`|off: the server has no quiz|
|`EntryNpc`|`uint`|`0`|`false`|`20011`|the entry person in the first villages; 0: none, and nobody can enter|
|`Places`|`int`|`200`|`false`|`200`|our choice: the most people in the hall, 1 to 1000|
|`MaxPrizeCount`|`int`|`0`|`false`|`10`|the highest count of a prize for each winner; 0: one stack, as far as the item goes|
|`Map`|`string`|empty|with `Enabled`|`metin2_map_oxevent`|the quiz map; put it in `Game:Maps:Closed` too|
|`Entry:X`, `Entry:Y`|`int`|none|with `Enabled`|`100`|where a player arrives, in meters from the corner of the map; not inside O or X (between them is fine)|
|`AreaO`, `AreaX`|`X`, `Y`, `Width`, `Height`|none|with `Enabled`|`{"X":10,"Y":10,"Width":20,"Height":20}`|the ground of yes and of no, in meters; an area holds its near edges, not its far ones|
|`Stands:N`|as above|empty|with `Enabled`||where those who are out watch; O, X and the stands do not overlap|

## Periods

Section: `Game:Periods`

Named periods with a start and an end, and the items every monster may also drop in them (see `docs/design/events/event-periods.md`). None by default. They begin and end while the server runs, and every player online reads a notice; changing the configuration needs a restart. A bad date or time zone, an end that is not after the start, a drop of a period or of an item that does not exist, or a chance or level range out of bounds stops the start with a line that says which.

Quests may name a period too (see [A quest of a season](../guides/writing-quests.md#a-quest-of-a-season)). What to know then:

- **Leave a period that a quest names here, with its old dates**, when it is over. A quest that names a period which is not here stops the start.
- A quest that is done once `each time` opens again when a period of its name **starts after the moment the player accepted**. Next year's dates do that, and so does a `Start` that is moved to later while the period runs: whoever had accepted before it can do the quest, and be paid, again. The server cannot tell the two apart and does not warn. Another `End` opens nothing.
- With more than one game process, give each **the same dates** and keep the clocks of the machines synchronised. Otherwise a quest is open on one and shut on another.
- A clock that jumps ahead ends a period early, and a quest that closes some days after it as well. The server writes a warning when its clock moves by a minute or more against the time that passed.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Game:Periods:TimeZone`|`string`|`Europe/Lisbon`|`false`|`America/Sao_Paulo`|Time zone of the dates below|
|`Game:Periods:Dates:<name>:Start`|`string`||`true`|`"2027-10-25 00:00"`|`yyyy-MM-dd HH:mm`; the period is on from this minute|
|`Game:Periods:Dates:<name>:End`|`string`||`true`|`"2027-11-02 00:00"`|It is over at this minute|
|`Game:Periods:Drops:N:Period`|`string`||`true`|`"halloween"`|The name of a period above (case does not matter)|
|`Game:Periods:Drops:N:Item`|`uint`||`true`|`50011`|An item of `item_proto`|
|`Game:Periods:Drops:N:Chance`|`decimal`||`true`|`0.5`, `100`|Percent, above 0 and up to 100, before the level difference, `Game:Rates:Item` and the bonuses, which count as for any common drop|
|`Game:Periods:Drops:N:MinLevel`|`byte`|`1`|`false`|`10`|Lowest level **of the monster**|
|`Game:Periods:Drops:N:MaxLevel`|`byte`|`255`|`false`|`60`|Highest level of the monster, included|
|`Game:Periods:People:N:Period`|`string`||`true`|`"christmas"`|The name of a period above. The NPC stands in the world while it is on, also after a restart inside it|
|`Game:Periods:People:N:Person`|`uint`||`true`|`20355`|The number of an NPC of `mob_proto`|
|`Game:Periods:People:N:Map`|`string`||`true`|`"metin2_map_a1"`|The map. Every channel that runs it has its own person|
|`Game:Periods:People:N:X`, `Y`|`int`||`true`|`600`, `500`|The place inside the map, as in its spawn files. When a spawn file already has this NPC within 10 of it, no second one is placed. Entries for one NPC within 10 of each other on one map (two periods that overlap) place him once, and he stays until the last of them ends|
|`Game:Periods:People:N:Direction`|`int`|`0`|`false`|`1`|As in the spawn files: 1 south, on to 8 south west; 0: any|
|`Game:Periods:People:N:DaysAfter`|`int`|`0`|`false`|`3`|Days he stays after the end of the period|

```json
{
  "Game": {
    "Periods": {
      "TimeZone": "Europe/Lisbon",
      "Dates": {
        "halloween": { "Start": "2027-10-25 00:00", "End": "2027-11-02 00:00" }
      },
      "Drops": [
        { "Period": "halloween", "Item": 50011, "Chance": 0.5, "MinLevel": 1, "MaxLevel": 75 }
      ]
    }
  }
}
```

## Features

Section: `Features`

Optional parts of the server ([how they work](../guides/features.md)). Each has a section with its name and is off until `Enabled` is `true`. A section with a name no feature has, or a bad value in a feature that is on, stops the start.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Features:<name>:Enabled`|`bool`|`false`|`false`|`true`|Turns the feature on. It is read at the start|

### Daily event

Section: `Features:daily-event`

At the hours of the calendar, or when a GM starts it, the monsters drop more items. Every player reads the start and the end in their language. The command is `/event start [minutes]`, `/event stop` or `/event status`; it needs the permission `event`. A GM that stops an event of the calendar stops it until the next one. With several cores, each follows the same calendar by the clock of its machine, so **keep the clocks synchronised (NTP)**: if not, the event starts and ends at different times on each. `/event` acts only on the core the GM is on, and an event started by it does not survive a restart.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`ItemDropPercent`|`int`|`0`|`true`|`50`, `100`|How much more likely every item drop is, `1` to `500`: `100` doubles it. The drops of all kinds count (metin stones too); the gold does not|
|`Maps`|`string[]`|empty|`false`|`["metin2_map_a1"]`|Only the monsters of these maps, and of their copies: a dungeon made from one of them has the event too. Empty: all maps. A name that no map has gives a warning at the start|
|`StaffMinutesPerDay`|`int`|`240`|`false`|`0`, `1440`|How many minutes a day `/event start` may use, on each core, counted by the time the event is on. The calendar does not count. `0`: it cannot be started. A restart begins the count again|
|`TimeZone`|`string`|`Europe/Lisbon`|`false`|`America/Sao_Paulo`|Time zone of the hours below|
|`Schedule:N:Days`|`string[]`|empty|`false`|`["Saturday", "Sunday"]`|Days it starts on. Empty: every day|
|`Schedule:N:Start`|`string`|`00:00`|`false`|`"20:00"`|Hour it starts at. It may cross midnight|
|`Schedule:N:Minutes`|`int`|`60`|`false`|`90`|How long it takes, `1` to `1440`|
|`Schedule:N:Period`|`string`|empty|`false`|`"halloween"`|A [period](#periods): the entry counts only inside it, and ends with it. A name that no period has stops the start|

```json
{
  "Features": {
    "daily-event": {
      "Enabled": true,
      "ItemDropPercent": 50,
      "Schedule": [
        { "Start": "20:00", "Minutes": 60 },
        { "Days": ["Saturday", "Sunday"], "Start": "15:00", "Minutes": 120 }
      ]
    }
  }
}
```

### Arena queue

Section: `Features:arena`

The queue for matches of one against one and two against two (see `docs/design/combat/arenas.md`). Off until `Enabled` is true. It is open only at the hours below, from level `MinLevel`, and with the fighters' own equipment. Commands: `/arena 1`, `/arena 2` (a party of exactly two, entered by its leader), `/arena leave`, `/arena yes`, `/arena no`, `/arena top [2]`, `/arena me`. Without a `Map` and its `Points`, a call that passes every check says that the arena is not available and the players stay in the queue.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`MinLevel`|`byte`|`50`|`false`|`50`|Lowest level that may enter|
|`UpperFrom`|`byte`|`75`|`false`|`75`|The second ranking starts here (50 to 74, 75 to 99); a pair counts by its highest level|
|`MaxMatches`|`int`|`10`|`false`|`10`|Matches at the same time; more wait in the queue|
|`Map`|`string`|empty|`false`|`metin2_map_a1`|The map of the matches (a map of this process that the client has: small, flat, outside a safe zone). A copy of it is made for each match. Empty: the arena is not available|
|`Points:TeamA`, `Points:TeamB`|list of `{X, Y}`|empty|`true` with a `Map`|`[{"X":800,"Y":800},{"X":802,"Y":800}]`|One to eight start points for each team (a match of n a side uses the first n, and only those are checked at the start; a pair needs two), in cells from the corner of the map (as the dungeons' entries). Each has to be inside the map, on walkable ground and outside a safe zone, or the start stops and the error is logged|
|`AnswerSeconds`|`int`|`20`|`false`|`20`|Time to answer `/arena yes`, `5` to `120`|
|`RefuseMinutes`|`int`|`2`|`false`|`2`|Wait of one who says no or does not answer, `0` to `60`|
|`OtherRankingAfterSeconds`|`int`|`90`|`false`|`90`|After this wait an opponent of the other ranking is accepted; that match moves no points|
|`BusySeconds`|`int`|`30`|`false`|`30`|Busy (trade, dungeon, war, dialog) for this long takes a player out of the queue|
|`RoundSeconds`, `PairRoundSeconds`|`int`|`90`, `150`|`false`|`90`|Time of a round for one against one and for two against two|
|`TimeZone`|`string`|`Europe/Lisbon`|`false`|`America/Sao_Paulo`|Time zone of the hours below|
|`Windows:N:Days`|`string[]`|empty|`false`|`["Saturday", "Sunday"]`|Days of the window. Empty: every day|
|`Windows:N:Start`, `End`|`string`|none|`false`|`"21:00"`, `"23:30"`|The window; it does not cross midnight (write two). No window given: every day 21:00 to 23:30 and Saturday and Sunday 14:00 to 19:00|
|`Season:Open`|`bool`|`false`|`false`|`true`|The points and rankings. While it is `false` the matches run and there are no points, no rankings and no waits for leaving; the record (matches, wins, losses, streak, best, last matches) is counted. `/arena top` and `/arena me` say that the season is closed; a client that asked for notices is shown the record. Open it when the season begins|
|`Season:MatchesToBeListed`|`int`|`10`|`false`|`10`|Matches in a list before a character is shown in it and has a rank (`0` to `1000`)|
|`Season:LeaveWaitMinutes`|`int`|`5`|`false`|`5`|Who leaves a match before the first round cannot queue for this long, and as much more for each time on the same evening, up to an hour (`0` to `60`; `0` is no wait)|
|`Season:DayChangesAtHour`|`int`|`6`|`false`|`6`|The day of the same-opponent limit (100 %, 50 %, then nothing) changes at this hour of `TimeZone`|
|`Season:Ranks:N:From`, `Pt`, `En`|list|the seven of the design|`false`|`{"From":1000,"Pt":"Soldado","En":"Soldier"}`|The ranks, from the lowest: the first has `From` 0, then going up; 1 to 20. Under `MatchesToBeListed` a character is "Por provar" / "Unproven". Giving the list replaces the default (it does not add to it)|

## Jobs

Section: `job` (array, defaults built in)

Starting stats and HP/SP growth per job. The list has one entry per job in this order: warrior, ninja, sura, shaman and lycan (see [the Lycan](#lycan-gamelycan)); both genders of a job share its entry. A list of 4 (without the Lycan) or 5 entries starts; any other number fails at startup.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`job:N:St`, `Ht`, `Dx`, `Iq`|`byte`|per job|`false`|`6`|Starting status points|
|`job:N:StartHp`, `StartSp`|`uint`|per job|`false`|`600`|HP/SP at level 1|
|`job:N:HpPerHt`, `SpPerIq`|`uint`|`40`, `20`|`false`|`40`|Max HP per HT, max SP per IQ|
|`job:N:HpPerLevelMin`, `HpPerLevelMax`|`uint`|`36`, `44`|`false`|`36`|HP gained per level: drawn once at each level-up (inclusive range) and saved on the character|
|`job:N:SpPerLevelMin`, `SpPerLevelMax`|`uint`|`18`, `22`|`false`|`18`|SP gained per level, drawn and saved like the HP|

## Lycan (`Game:Lycan`)

A fifth class, which the classic game does not have (look 8). **He is male only.** **Off by default.** The original client has no screens for it.

|Key|Type|Default|Notes|
|---|---|---|---|
|`Game:Lycan:Enabled`|`bool`|`false`|Off, creating one is refused like any failed creation and nothing else changes. A character made while it was on still enters when it is off (our choice)|

On, it is made from level 1 in all three kingdoms (our choice: no public source gives a condition). Its claws and armour are the third thing below; the shipped item table has none yet.

|What|Value|Source|
|---|---|---|
|VIT, INT, STR, DEX at the start|6, 2, 2, 6|[status page](https://ro-wiki.metin2.gameforge.com/index.php/Status)|
|HP|600, 40 a VIT, 36 to 44 a level|[HP page](https://de-wiki.metin2.gameforge.com/index.php/Trefferpunkte)|
|SP|200, 20 an INT, 18 to 22 a level|the growth: [SP page](https://de-wiki.metin2.gameforge.com/index.php/Magiepunkte); the base has no public source (the other classes' 200)|
|Attack|twice the level + VIT + DEX + INT; STR gives none|VIT's 1 and STR's none: the status page; DEX and INT: our choice|
|Equipment|claws (weapon subtype 8) and items with the Lycan's mark; of the rest only what is closed to none of the four classes, and no weapon of theirs (but the wedding's) nor a costume|our choice|
|Movement and attack pace|timed by the male ninja's motions|our choice, until it has its own|
|Quests|`by class` may have a `lycan` line; without one he has the warrior's|our choice|

The points are the entry `job:4`. A `job` list of four is completed with the built-in one, whether the option is on or off.

### The Lycan's skills

With the option on, the server adds six rows to the skill table (no client table has them); a row of `skilltable.txt` with the same number takes the place of the built-in one.
He has one path, Instinct, chosen at level 5 with the Old Woman of the first quests (our choice; the second path is refused, also to `/skillgroup`). A character that
exists keeps what he learned with the option off, and cannot use it. K is the skill's power, the same table as every class; AW the attack value; SP is paid at each use.

| Number | Skill | Damage or effect | SP (1, M1, G1, P) | Wait | Targets |
|---|---|---|---|---|---|
| 170 | Shred | 1.1 AW + (0.3 AW + 1.5 STR) K, +20 % critical, bleeding | 45, 90, 122, 165 | 12 | 5 |
| 171 | Wolf's Breath | 2 AW + (AW + 3 DEX + 5 STR + VIT) K, faint | 46, 100, 138, 190 | 20 | 10 |
| 172 | Wolf's Claw | 3 AW + (0.8 AW + 6 STR + 2 DEX + VIT) K, +20 % critical, defence -1 to -37 and speed -1 to -12 | 45, 90, 122, 165 | 12 | 5 |
| 173 | Wolf Pounce | AW + (1.6 AW + 200 + 7 DEX + 7 STR) K | 45, 90, 122, 165 | 12 | 5 |
| 174 | Crimson Wolf Soul (himself) | attack +7 + (4 INT + 13) K, piercing 1 + 0.4 INT K 0.24 %; 45 + 60 K seconds, and SP each second (3, 13, 20, 30); ends without SP | 32, 140, 216, 320 | 2 | |
| 175 | Indigo Wolf Soul (himself and the party members in reach) | attack speed +20 K %, arrows miss 1 + 10 K %; 200 seconds | 91, 190, 260, 355 | 300 | |

Bleeding bites like poison, ten times every `Skills:StatusIntervalSeconds`, each bite at the rate of our poison (our choice; the page gives 5 %): on a monster by
its rank (`Skills:PoisonRateByRank`), on a player `Skills:PoisonRatePlayer`. With the shipped rates one bleeding takes at most 80 % of an ordinary monster, **25 % of a
boss** (rank 4) and 1 % of a king (rank 5); a player loses at most 50 % and is never killed.
It stops natural recovery, kills a monster but never a player,
never runs together with poison, takes once on a monster and not on one more than 7 levels above. The cure of bad states ends it, the antidote does not (our choice).

Sources: the skill pages of https://de-wiki.metin2.gameforge.com (Zerreißen, Atem_des_Wolfes, Wolfsklaue, Wolfssprung, Purpurwolfseele, Indigowolfseele) and its page of states.
**Our choice** (no public source): the rate of the bleeding on monsters; the numbers 170 to 175; the reach (3, 5, 3 and 8 metres); the waits read as seconds; a wait of 2 for the crimson soul at its first
level; the chance to bleed (5 + 15 K %) and to faint (5 + 10 K %) and the 2 seconds of the faint; the claw's effects landing on every hit for 10 seconds; the bleeding
drawn as poison (the client has no mark for it); the jump of Wolf Pounce: for 2 seconds after a cast on a victim in reach the movement check takes a way towards that victim, not past it, no longer than the way to it at the cast (and 25 units) nor than the skill's reach, also with
nothing saved of the walking budget, never on top of it. The shield penetration the page gives the indigo soul from G2 has no number and is not there. Each of the six skills asks for a claw in the hand, at the cast and at every hit.

### The Lycan's claws, armour and bonuses

All of this is with `Game:Lycan:Enabled` on; off, anti flag 64 is ignored, a weapon of subtype 8 is like any other for the four classes, and apply types 103 to 107 are
left out at load with the usual warning.

A claw is a weapon of subtype 8: only the Lycan wears it, it counts in close skills, and its blows are timed by the daggers' motions. The item table marks his own body
armour and helmets with anti flag 64 (the bit after the shaman's; our choice): no other class wears a marked one, and the Lycan does, also one closed to all four. On any
other kind of item the flag counts for nothing, and the server says so at the start, once, with the first item numbers. A costume is closed to him, marked or not. No claw or armour of his ships with the server: a new one starts with potions only (`Game:NewCharacter:Items:Lycan`).

| Apply type | Number | What it does |
|---|---|---|
| `ATTACK_BONUS_LYCAN` | 103 | strong against Lycans, % |
| `RESIST_LYCAN` | 104 | defence against Lycans, % |
| `RESIST_CLAW` | 105 | defence against claws, % |
| `BLEEDING_PCT` | 106 | chance, %, that a plain blow makes the victim bleed (the rules of Shred's bleeding) |
| `BLEEDING_REDUCE` | 107 | taken off the per mille of each bite on a player, never down to nothing |

The kinds of bonus are those of the public pages [Bonuses](https://en-wiki.metin2.gameforge.com/index.php/Bonuses) and
[Three Emperors Shield](https://en-wiki.metin2.gameforge.com/index.php/Three_Emperors_Shield). **Our choice:** the numbers, the mark, how resistance lowers the bleeding,
and strong against Lycans (no page has it; without it he would be the only class nothing is strong against). The original client shows no line for these five.

## Movements

Section: `Movements`

The log of item and yang movements (what moved, why, from whom to whom; see `docs/design/items/item-history.md`). The lines are written in the transaction of the change itself and only ever added, so the tables grow all the time: see [how much they grow and how to keep a copy](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/item-history.md#size) before the first public test.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Movements:RetentionDays`|`int`|`0`|`false`|`90`|Lines older than this many days are deleted, **from the first start and for good**. `0` keeps everything and the purge does nothing|
|`Movements:BatchSize`|`int`|`2000`|`false`|`5000`|Lines deleted per statement, so the tables are never locked for long|
|`Movements:Pause`|`TimeSpan`|`00:00:00.1`|`false`|`00:00:00.5`|Between two of those statements, for the writes of the game. With the defaults about 5000 lines a second go; see `docs/design/items/item-history.md` before turning the retention on with a year of lines behind|
|`Movements:Interval`|`TimeSpan`|`01:00:00`|`false`|`00:30:00`|Time between two runs of the purge and of the size check|
|`Movements:WarnRows`|`long`|`50000000`|`false`|`10000000`|The server logs a warning, at start and at every interval, when the item or yang table holds more lines than this (counted as the span of the ids, never with a `COUNT`). `0` turns the warning off. It does not delete anything|

The server does not start with a negative `RetentionDays` or `Pause`, or with `BatchSize` or `Interval` at 0. At the start the log says for how long the lines are kept.

The totals of consumables and of yang picked up (one line per player and minute) are always on; their window is not a setting.

## The kingdom war

Section: `Game:KingdomWar` ([design](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/combat/kingdom-war.md)). **Not playable yet:** the kingdoms sign up, fight through their access grounds, on the Holy Land hit each other and fall, round one puts the weakest kingdom out, round two decides the winner, and the last boss gives its kingdom the bonus. The load measurements are still to do.
Leave it off. Staff lead it with `/kingdomwar announce <minutes>`, `open`, `status`, `close` (no more sign-ups) and `stop` (everybody home); each use is logged, and the command needs the permission `kingdomwar`. With `Enabled` the server does not start with a mistake in the settings or in `kingdom-war.json` (data folder; no grounds ship).

|Key|Type|Default|Notes|
|---|---|---|---|
|`Enabled`|`bool`|`false`|off: the server has no kingdom war|
|`MinLevel`, `MaxLevel`|`int`|`50`, `99`|who may sign up|
|`Places`|`int`|`100`|characters of one kingdom, at most 300|
|`AwayMinutes`|`int`|`10`|who is away from the grounds this long loses his place to the next one; his account stays bound to him|
|`GateSeconds`|`int`|`10`|from the key on the seal to the move|
|`KeyHoldSeconds`|`int`|`0`|our rule, off at 0: set from 30 to 3600, the key is for the seal and does not stay in a bag; after this long it goes back to the boss, and after three times this long in bags, all holders together, nobody takes it for as long|
|`ExperiencePercent`, `MonsterDrops`|`int`, `bool`|`100`, `true`|what the war's monsters give: experience, 0 to 100 percent, and drops|
|`RoundPoints`|`int`|`250`|end rounds one and two|
|`MonsterPoints`|`int`|`1`|a monster in round two|
|`Points:From30`, `From40`, `From50`|`int`|`1`, `2`, `3`|a victim by level|
|`SameVictimSeconds`|`int`|`300`|the same killer and victim count again after this|
|`AccessMinutes`, `RoundOneMinutes`, `RoundTwoMinutes`, `BossMinutes`|`int`|`15`, `20`, `20`, `10`|time limits|
|`AfterBossSeconds`|`int`|`60`|after the last boss, before everybody goes home|
|`Falls`|`int`|`3`|falls on the Holy Land that put a character out|
|`ProtectSeconds`, `StandUpFull`|`int`, `bool`|`5`, `true`|standing up again|
|`ExpBonus`, `DropBonus`, `BonusHours`|`int`|`50`, `20`, `12`|the winners' bonus; each percent at most 200|

Other limits: `RoundPoints` 1 to 10000, `Falls` 1 to 20. The file is at most 1 MB. Its maps are in `Game:Maps:Closed`, are no map a kingdom starts on and
no dungeon's; the Holy Land's map is not an access ground's. Everything that stands somewhere stands on ground that can be walked, and `keyItem` is no dungeon's key.

An access ground with no `monsters` takes its map's own regen files (`regen.txt`, `stone.txt`, `boss.txt`, `npc.txt`), with their counts and times,
as a map of the world does; the start refuses a map with none. The boss and the seal are always those of `kingdom-war.json`.

`kingdom-war.json` (places are meters from the corner of the map; `count` is 1 if left out):

```text
{
  "npc": <Battle Administrator>,
  "keyItem": <an item of one cell that nothing else gives>,
  "access": {
    "shinsoo": {
      "map": "<map>",
      "entry": { "x": , "y": },
      "monsters": [ { "monster": , "x": , "y": , "count": } ],
      "boss": { "monster": , "x": , "y": },
      "seal": { "npc": , "x": , "y": }
    },
    "chunjo": { ... }, "jinno": { ... }
  },
  "holyLand": {
    "map": "<map>",
    "start": { "shinsoo": { "x": , "y": }, "chunjo": { ... }, "jinno": { ... } },
    "monsters": [ { "monster": , "x": , "y": , "count": } ],
    "respawnSeconds": ,
    "boss": { "monster": , "x": , "y": }
  }
}
```

## Running stamina (`Game:Stamina`)

The rule and what the client is told are in `docs/design/characters/running-stamina.md`.

|Key|Default|Meaning|
|---|---|---|
|`Enabled`|true|Off: nothing falls and nobody is made to walk|
|`Base`|800|The maximum, before the vitality and worn bonuses|
|`PerVitality`|5|More maximum for each point of vitality|
|`FallPerSecond`|25|The fall while running after an attack|
|`AfterAttackSeconds`|20|It falls only this long after an own attack|
|`StandSeconds`|3|Standing this long, it is full again|
|`WalkSeconds`|5|Walking this long, it is full again|
|`FruitCakeItem`|50022|The item that fills it; 0 for none|
