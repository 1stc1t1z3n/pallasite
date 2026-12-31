# Differences for plugins written for Quantum Core X

This document records what changed in the API that plugins use: the `src/Libraries/CorePluginAPI` project, namespace
`Pallasite.API`. Anything that forces a plugin to change its code or to be recompiled counts as a break. That
includes:

- a member removed or renamed;
- a different signature or type;
- a new member on an interface that plugins implement;
- a new optional parameter (the source still compiles, but the old binary no longer finds the method).

The entries start at the merge of the upstream project (#1) and run from the newest to the oldest. Numbers such as
"#187" or "PR 253" are pull requests of the old public repository,
[1stc1t1z3n/quantum-core-x](https://github.com/1stc1t1z3n/quantum-core-x), where this work was done before the project
became Pallasite. A PR that changes `CorePluginAPI` adds its entry here.

The names are the ones of Pallasite (`Pallasite.API`, `Pallasite.Protocol`, `Pallasite.Networking`, ...). A plugin
written for Quantum Core X replaces `QuantumCore` with `Pallasite` in its namespaces, project references and assembly
names, and then follows the entries below.

**General rule:** after updating the server, recompile the plugins against the new `CorePluginAPI`. A plugin compiled
against an old version can fail to load or throw `MissingMethodException` at runtime.

## A setting that cannot be read

Breaking for a plugin that catches the binder's error: `BindOptions` (`OptionsExtensions`, on a section and a target) throws `OptionsValidationException` for a value that cannot be read as its type, where the `InvalidOperationException` of the binder came before; it names the key and never the value. `BindOptions` on an `OptionsBuilder` also registers the class to be read before the server starts, so that such a value stops the start. `OptionsExtensions.ReadBoundSettings` and `GetSettings<T>` are new.

## The core handles packet 106

The core now has the handler of `ChangeNameRequest` (the new name of a marked character). A plugin or feature that
registers its own handler for it fails at start, as for any packet with two handlers; remove it.

## A fifth class, the Lycan

Breaking once a realm sets `Game:Lycan:Enabled` (off by default), and for characters made while it was on. `EPlayerClass.LYCAN` (4) is a fifth value and `EPlayerClassGendered.LYCAN_MALE` (8) a ninth look. `IPlayerEntity.AntiFlagClass` is 0 for him: he has no item flag of his own, so what he may wear is a rule of the server. Before the option is turned on, look in every plugin for:

- arrays or tables indexed by class (four places) or by look (eight);
- a switch over the four classes, which now meets a fifth value;
- `(anti & AntiFlagClass) == AntiFlagClass` as "this class cannot use it": with 0 it is true for every item.

His skills add `ESkillCategoryType.LYCAN_SKILLS` (6) and six values of `ESkill` (170 to 175): a switch over either meets them.

His equipment adds `EAntiFlags.LYCAN` (64), `EApplyType` 103 to 107 and `EPoint` 150 to 152. The server's own apply types are no longer everything from `ApplyTypes.FirstOwn` up: a plugin that tests `>= FirstOwn` uses `ApplyTypes.OfTheTables(type, lycan)`, `lycan` being `Game:Lycan:Enabled`.

## Poison and fire with no giver

`IEntity.Damage` and both `IBehaviour.TookDamage` take `IEntity?` as the attacker: it is null for a tick of poison or
fire whose giver is no longer there. A plugin that implements either allows for the null.

## A cache store tells the time left of a key

Not breaking: `IRedisStore`, and `ICacheManager` through it, gains `TimeToLiveAsync`, with a default body that returns `null`. A store that keeps the default makes a start that finds a lease held wait the whole length of that lease plus 2 s before it refuses.

## `IGuildManager.AddMemberAsync` refuses a guild at war

It returns `false` for a guild that waits for a war or fights one, as for a full or a deleted guild (nothing changes). The signature is the same; a plugin that adds members and reads `false` as "full" asks `IsAtWarAsync` to tell the two apart.

## Command names without case

Command names are compared without case (`/PKMode` is `/pkmode`). Two commands whose names differ only in case stop the start, as two with the same name do: a plugin with such a pair renames one. The right of a group is asked by the name as it is registered.

Not breaking: `EPoint.LEVEL_STEP` (25) is new, only told to the client. A plugin that switches over every `EPoint` value takes it into account.

## A movement reason of its own for the mark of the scroll of return

`MoveReason` gains `ReturnScrollMarked` (54): the line written when a scroll of return takes or loses its mark, which was `UpgradeSuccess` (6). Lines written before keep 6. A plugin that switches over every `MoveReason`, or that counts upgrades by 6, takes the new value into account and is recompiled.

## No question about the mark of a general

`IGuildManager.IsLeaderAsync` is gone: the mark of a general gives no right by itself. A plugin that asked it asks who owns the guild (`GuildData.OwnerId`) or what the member's rank may do (`HasPermissionAsync`).

## Disbanding names who asks

`IGuildManager.TryDisbandGuildAsync(guildId, ownerId, token)`: it takes the character who disbands and returns false, changing nothing, when he does not own the guild (as it does at war). A plugin that calls it passes the owner; one that implements the interface checks it in the same transaction as the removal.

## With `waves.around`, `maxAlive` counts only the helpers

Breaking for configuration: in a dungeon file, `maxAlive` of waves that have `around` counted every monster of the copy; it now counts the living helpers alone (the limit of monsters of the copy still holds). A file that raised it to leave room for the boss and the rest of the room lowers it by what it added. Waves without `around` are as they were.

## A donation of experience no longer goes through `IGuildManager.AddExperienceAsync`

The player's charge and the guild's credit are written together (`WriteBehindQueue.DonateGuildExperienceAsync`). The method stays in the interface, but a plugin that replaces or wraps it is no longer called for a player's donation.

## Items given to the objects of a dungeon

`IDungeonGuards` (namespace `Pallasite.Game.Dungeons`, in `Game.Server`) has a new member, `bool Takes(IEntity npc, IPlayerEntity player, ItemInstance item)`: the give of an item to an object of a dungeon. Whoever implements the interface must add it (return false when the NPC is not one of its objects).

## The guild experience table no longer gives the number of members

`IGuildExperienceManager.GetMaxPlayers` is gone: the limit follows from the guild level (`GuildConstants.MaxMembers`, or `GuildData.MaxMemberCount`). A plugin that implements the interface removes the method. A plugin that replaces the server's table implements `ILoadable` too: the table is now loaded at start (before, it never was, and no guild could go up a level). The second column of `data/exp_guild.csv` is not read; the log warns once when it differs from the rule. The `Guilds.MaxMemberCount` column is still written, for an older build, and never read.

## An unknown option on the command line stops the start

Breaking for configuration: `Pallasite.Game` and `Pallasite.Auth` ignored an option they did not know and started; now they refuse it, list the ones there are and end with the code 1. `Pallasite.Single` refused every option, with the code 0; now it takes the same ones. A setting with its section (`--Hosting:Port=13001`, `--Database:Provider mysql`) goes on, and so do .NET's own (`--environment`, `--urls`, `--contentRoot`, ...). A plugin that reads a setting of its own without a section from the command line puts it in a section, or in an environment variable or `appsettings.json`, where nothing changed.

## A quest in JSON is no longer read

Breaking for configuration: a `<id>.quest.json` in `quests/` or `quests/shipped/` stops the start, which names each such file. A quest is a script, `<id>.quest`: `docs/guide/guides/writing-quests.md`, "From a quest in JSON", says where each field goes and which names to keep so that players go on. A file that only switched a shipped quest off (`"enabled": false`) becomes a line in `Game:Quests:Off`. A file left in `quests/shipped/` by an older version is taken away. The texts files `<id>.json` and `realm.json` are read as before.

Breaking for code: the protected members `Quest.MarkToday` and `Quest.ServerFlag` are removed (nothing used them any more).

## The Soul Stone is a script

Breaking for configuration: `Game:Skills:SoulStoneId` (`SkillsOptions.SoulStoneId`) is no longer read; the start logs a warning while it is set. The item is named in `quests/shipped/soul_stone.quest`: a realm with another number copies that file to `quests/` and changes it there. The texts `quests.soul-stone-*` stand in the same file. The training itself (its cost in alignment, its chance, its wait) is still the engine's, and the grades, the reads and the wait that players have saved go on.

Breaking for code: the quest classes `GrandMasterQuest`, `TestQuest` (an example) and `LevelUpQuest` (empty) and the fields `Texts.Quests.SoulStone*` are removed.

## The Biologist is a script

Breaking for configuration: `biologist.json` is no longer read. Its levels stand in `quests/biologist.quest`, which the realm writes (`docs/guide/guides/biologist.md` has a whole script and says where each field went), and the bonuses must be allowed in `Game:Quests:Limits:LastingBonuses`. The start stops while the old file is there and the realm has no such script, and logs a warning when it has both. What players have saved in the quest `biologist` goes on, bonuses included. The types under `Pallasite.Game.Biologist`, `BiologistQuest` and `Texts.Biologist` are gone. `CorePluginAPI` is untouched.

## The horse's levels are a script

Breaking for configuration: `horse_tests.json` is no longer read. Its rides, hunts and big tests stand in `quests/horse_training.quest`, which the realm writes (`docs/guide/guides/horse-training.md` has a whole script and says where each field went). The start stops while the old file is there and the realm has no such script, and logs a warning when it has both. `HorseOptions.MedalItem` is removed and its key under `Game:Horse` is ignored, with a warning. What players have saved in the quest `horse_training` goes on. The keys `horse.train.*` of the server's own texts are gone: the lines stand in the script.

## The first horse's test is a script

Breaking for configuration: `HorseOptions.FirstLevel`, `FirstTestMonster`, `FirstTestKills`, `FirstTestMinutes`, `FirstPrice` and `SealHours` are removed, and their keys under `Game:Horse` are ignored: the start logs a warning for each one that is set. The numbers stand in `quests/shipped/horse.quest`; a realm that wants others copies the file to `quests/horse.quest` and changes the copy. What players have saved in the quest `horse` goes on. The ticket, the revival and the horse's name are the quest class with the id `stable`: a realm that listed `horse` in `Game:Quests:Off` to close them lists `stable` as well.

## Potion brewing

Not breaking: `MoveReason.Brewed` (45, what a brew takes and gives) is new.

## Quest texts: new keys in `sino_01`, `sino_02`, `sino_05`, `sino_06`, `sino_07` and `sino_d1`

Nothing breaks for a plugin. A realm that replaces lines of these quests in its own `quests/<id>.json` has to change the keys, because each talk is now one text that wraps by
itself where it was several lines cut by hand.

| Quest | Old keys | New key |
|---|---|---|
| `sino_01` | `captain.1` to `captain.5` | `captain.hello` |
| | `captain.6` to `captain.10` | `captain.stone` |
| | `guard.1` to `guard.3` | `guard.hello` |
| | `guard.4` to `guard.7` | `guard.potions` |
| | `guard.rewarded.1` to `.4` | `guard.rewarded` |
| `sino_02` | `shop.1` to `shop.5` | `shop.hello` |
| | `armor.1` to `armor.6` | `armor.hello` |
| | `armor.rewarded.1` to `.3` | `armor.rewarded` |
| | `buy.step`, `equip.step` | `potion.step`, `worn.step` |
| `sino_05` | `captain.1` to `captain.3` | `captain.hello` |
| | `captain.4` to `captain.6` | `captain.group` |
| | `captain.rewarded.1` to `.4` | `captain.rewarded` |
| `sino_06` | `trial.1` to `trial.6` | `trial.hello` |
| | `trial.7` to `trial.9` | `trial.wolves` |
| | `trial.rewarded.1` to `.4` | `trial.rewarded` |
| `sino_07` | `smith.1` to `smith.5` | `smith.hello` |
| | `captain.1`, `captain.2` | `captain.fits` |
| | `captain.3` to `captain.6` | `captain.heard` |
| | `village.0`, `village.1`, `village.2`, `village.3` | `village.else`, `village.shinsoo`, `village.chunjo`, `village.jinno` |
| `sino_d1` | `patrol.1`, `patrol.2` | `patrol.hello` |
| | `round.step` | `kills.step` |
| | `mob.105`, `mob.106`, `mob.107` | `prey.to12`, `prey.to15`, `prey.above` |

These keys are gone, because the script has no name for their line any more: `guard.full`, `guard.busy`, `armor.full`, `armor.busy`, `captain.full`, `captain.busy`, `trial.full`, `trial.busy`, `patrol.full` and `patrol.busy` (the server's own words are used;
`quests/realm.json` replaces them for every script), and the lines of the panel `guard.step`, `helmet.step`, `report.step` of the first two and `trial.back` of `sino_06`. `captain.back` of `sino_07` and `patrol.back` of `sino_d1`
have no key of their own.

## Questions to the player: `InternalQuest.AskAsync` has a plain no, and returns `QuestionAnswer?`

Breaking for code that calls it (the class is public in `Pallasite.Game.Quest`, outside `CorePluginAPI`). `InternalQuest.AskAsync(lines, params string[] options)` returned `byte?`, the index of the chosen option. It is now `Task<QuestionAnswer?> AskAsync(IEnumerable<string> lines, string yes, string no, string? never = null)`. The new enum `QuestionAnswer` is `Yes`, `No` or `Never`. The server shows `yes`, then `never` if given, then `no`: the plain no is the last option, which is the one the client answers on Esc. The result is still null if `CloseAsk` cancelled the question. A caller that compared the index with 0 compares with `QuestionAnswer.Yes`.

## The bag can hold the key of a dungeon: `ItemInstance.IsKey`

With the key items of [dungeon-pieces.md](../design/dungeons/dungeon-pieces.md) (P2), `IPlayerEntity.Inventory.Items` can list an item that is no item of the player: a key that lives
in memory while a dungeon runs and has no row. It has `ItemInstance.IsKey` set. A plugin that counts the bag by item number, or takes from it, must pass over such an item.
Nothing breaks at compile time, and the server writes no row for one.

## Items lost at death: `MoveReason.DroppedAtDeath`, `EAntiFlags.PK_DROP`, `EItemType.QUEST`

New enum members only; no plugin has to change. `MoveReason.DroppedAtDeath` (41) is the operation of the items a negative rank loses at a death, and yang or items under it are only moved,
not made or destroyed. `EAntiFlags.PK_DROP` (bit 14) marks an item that never falls at a death. `EItemType.QUEST` (18) is the type of a quest item.

## The client is shown what a bound item refuses: `IPlayerEntity.ItemManager`, `ItemExtensions.AntiFlagsOnTheWire`

- `IPlayerEntity` has a new member, `IItemManager ItemManager { get; }`, which a plugin that implements it (a test double) adds.
- `ItemInstance.AntiFlagsOnTheWire(ItemData?)` gives the anti flags of this very item: the table's plus giving, dropping, selling, the storage and a private shop when it is bound.
  `SendItem` and the storage window put it in the existing `AntiFlags` field of `SetItem` / `SafeboxSetItem`; the packet layout does not change.

## Scores: set, raise, recent entries, class and guild: `ScoreChange`, `ScoreEntry`, `ScoreLine`, `IScores`

- `ScoreChange` has two new optional members, `Op` (`ScoreOp.Add` by default, `Set`, `RaiseTo`) and `From`, with the factories `ScoreChange.SetTo(list, player, value)`
  (a streak ends with 0) and `ScoreChange.RaiseTo(list, player, from)` (a best streak: the number becomes the one of the list `from` when that is more, after the
  other changes of the call). A plugin compiled against the old constructor must be recompiled.
- `IScores` has two new members, which a plugin that implements it (a test double) adds: `AddAsync(changes, entries, token)` writes `ScoreEntry` rows in the same
  transaction as the changes (the newest `ScoreEntry.Keep` = 10 of each character and list stay), and `RecentAsync(player, list, token)` reads them, newest first, as
  `ScoreRecord` (the other character's name and level are read from the characters and are empty when it was deleted).
- `ScoreLine` has two new optional members at its end, `Class` and `Guild`, read from the character and the guilds in the same query as the best.

## Characters keep their slot: `SlotInUseException`, `IPlayerManager.CreateAsync`

- `SlotInUseException` is new: a create whose slot another create of the account took at the same moment. Nothing to change in a plugin.
- The server's `IPlayerManager.CreateAsync` takes the slot (after the account) and returns null when the slot is not free or not one of the
  account's, or no kingdom was chosen; it no longer throws for these. `PlayerData.Slot` is now stored with the character and never changes.
- `PlayerData.Shape` is new: the body shape chosen at the create, shown when no armour or body costume is worn. `BodyPart` stays what is worn.
- `IPlayerManager.CreateAsync` looks at the name itself, after the slot and the kingdom, and throws `NameInUseException` when it is
  taken: a caller no longer needs `IsNameInUseAsync` first.
- `ICachePlayerRepository` gains `KeepTempEmpireAsync` and `GetKeptEmpireAsync`, and `GetTempEmpireAsync` answers the kept kingdom first: the kingdom kept from the last character deleted,
  which the select screen no longer changes. An own implementation of the interface adds both.

## The kill event of a quest says which monster died

`Pallasite.Game.Quest.QuestEventArgs` (the record that a quest event carries) takes one more optional parameter at the end, `IEntity? Victim`. For a `Kill` event it is the monster that died, so a quest can ask who was near it. Code that builds the record or reads it compiles as before; a plugin compiled against the old version has to be recompiled, because the constructor and the record's `Equals` changed.

## The option `Game:Quests:StrictTexts` is now `Game:Quests:RefuseBadTexts`

The option that stops the start of the server for a quest text that breaks the limits of the writing guide has a name that says what it does. `QuestOptions.StrictTexts`
is `QuestOptions.RefuseBadTexts`, and the key in `appsettings.json` changes with it; the old key is no longer read (a settings file that still has it starts with the
check off). Nothing else changes.

## PvP modes: `IPlayerEntity.PvpMode` and `IPlayerEntity.Marked`

- `IPlayerEntity` gains `PvpMode` (`EPvpMode`) and `Marked` (`bool`), default members that answer peaceful and not marked, so a plugin that implements the interface still compiles; recompile to pick them up (docs/design/combat/pvp-modes.md).

## The Fugitive's Cape: `IPlayerEntity.RankHidden`

- `IPlayerEntity` gains `RankHidden` (`bool`), a default member that answers false, so a plugin that implements the interface still compiles; recompile to pick it up (docs/design/items/special-slots.md).

## The shared NPC events belong to the host: `GameEventManager` is no longer static

`Pallasite.Game.GameEventManager` was a static class holding the click and give events every player shares (the shops). It is now a sealed class, one instance for each host,
registered as a singleton in the services. A plugin that called `GameEventManager.RegisterNpcClickEvent(...)` or `RegisterNpcGiveEvent(...)` takes the instance from its services
(`GetRequiredService<GameEventManager>()`) and calls the same methods on it. `OnNpcClickAsync` and `OnNpcGiveAsync` are instance methods too. The events of a quest, which live on the
player's quest instances, are not changed. A plugin compiled against the old static class has to be recompiled.

## A quest names the button of its NPC event in the player's language

`Quest.RegisterNpcClickEvent` (the base class of the quests of the game server) takes one more optional parameter, `Pallasite.API.Text? label`. When an NPC has
several things to offer the button shows the `label` in the language the player has at the click, and the `name` when there is none. A quest that
registered an event compiles as before; a quest compiled against the old signature has to be recompiled.

## An array of arguments is the arguments: `Text` and `SendText`

- `Text.Format(Language, object?[])`, `Text.Line(object?[])` and `SendText(Text, object?[])` were added. An array passed to a text now fills its placeholders one by one; before, it was taken as one argument and printed as "System.Object[]". A plugin that wants the array printed as one value passes it as `(object)array`. Source compatible; recompile to pick up the new overloads.

## Giving up a match: `IArenaMatches`

- `IArenaMatches.Leave` returns `bool` instead of `void`: true when the player was in a match and has given it up, which
  counts as a defeat; false when he was in none. A plugin that calls it is recompiled; one that implements it returns the
  answer.

## The session lasts as long as its connection: `IRedisStore`

- `IRedisStore` (and so `ICacheManager`) gained `RenewOrRestoreAsync(string key, object value, TimeSpan expiry, string dependentKey, object dependentValue)`: in one step, 1 if the key held the
  value and its expiry was renewed, 2 if the key was gone and was set to the value, 0 if it holds another value; unless 0, the dependent key gets the same treatment. A new member on an interface a plugin
  may implement: whoever implements `IRedisStore` or `ICacheManager` adds it, with the same JSON comparison as `ExpireIfEqualsAsync`.

## New guilds: ranks in the founder's language

- `IGuildManager` gained the overloads `CreateGuildAsync(name, leaderId, language, token)` and
  `ReserveGuildAsync(name, leaderId, language, token)`: the ranks of the new guild are named in the founder's language. New
  members on an interface a plugin may implement. The old overloads stay and name the ranks in English ("Leader", "Member"). The game now calls the new ones: a plugin's own `IGuildManager`, or a test substitute of it, must answer them too (a substitute that only answers the old overloads returns null for the new ones).

## Leaving and expelling: `IGuildManager`

- `IGuildManager` gained `TryRemoveMemberAsync(guildId, playerId)`: removes a member of that guild and starts its waiting
  time, unless the guild has a war that waits to start or runs (checked in the same transaction). A new member on an
  interface a plugin may implement. `RemoveMemberAsync` is unchanged.
- `IGuildManager` also gained `SetMemberRankAsync(guildId, playerId, rank)` (rank 2 to 15, never the owner's).
- The removal now also clears `GuildId` of the player row, as adding a member sets it.

## Features (ADR-008)

`src/Libraries/CorePluginAPI/Features` is the way to add to the server: `IFeature` and the events. See `docs/guide/guides/features.md`.

- **Six interfaces of `Pallasite.API.PluginTypes` are removed.** Nothing called them, so a plugin that had them did nothing with them, but it
  no longer compiles:

  | Removed | Use instead |
  |---|---|
  | `IServiceCollectionPlugin.ModifyServiceCollection` | `IFeature.Configure`: it adds the feature's own classes, options, commands, quests and packet handlers. It cannot replace a service of the core; only the executable (`Program.cs`) can |
  | `ISingletonPlugin.InitializeAsync` | `IFeatureBuilder.Add<T>()`: one instance, created at the start with its services. There is no asynchronous start |
  | `IGameTickListener.PreUpdateAsync`, `PostUpdateAsync` | `IGameTimers.Every(period, work)`, on the tick. Nothing runs before or after each tick |
  | `IConnectionLifetimeListener.OnConnectedAsync`, `OnDisconnectedAsync` | `IOn<PlayerEntered>` and `IOn<PlayerLeft>`: the player in the world. A connection that did not get there has no event |
  | `IGameEntityLifetimeListener` (created, deleted) | `IOn<PlayerEntered>` and `IOn<PlayerLeft>` for players, `IOn<MonsterKilled>` for a death. The spawn and despawn of the other entities have no event |
  | `IPacketOperationListener` | Nothing: packets are not listened to. `IFeatureBuilder.AddPacketHandler<T>()` handles one the core does not |

  The new ones are synchronous: they run on the tick and return at once, where the old ones returned a `Task`.
- `ICommandManager` gained `Register(Type command)`. Registering two commands with one name throws `InvalidOperationException` with both
  classes (it was an `ArgumentException` without them).
- `IQuestManager.RegisterQuest` throws `InvalidOperationException` for a bad id or one another quest has. It used to write a line in the
  log and leave the quest out. The quests of the server are still loaded one by one.
- `ICommandHandler`, `ICommandHandler<T>`, `CommandContext` and `CommandContext<T>` moved from the assembly `Game.Commands` to
  `CorePluginAPI`. The namespace is the same: recompile.
- `[PlaceholderHandler]` is new: a handler with it only stands in for something missing, and a feature may take its packets.
- `GamePacketLocationProvider` is internal.

## Guild wars: `IGuildManager` and `GuildData`

- `IGuildManager` gained `TryDisbandGuildAsync` (removes the guild unless it has a war that waits to start or runs,
  checked in the same transaction) and `IsAtWarAsync` (two new members on an interface a plugin may implement).
  `RemoveGuildAsync` is unchanged and removes the guild whatever its wars (its war rows go with it).
- `GuildData` gained `LadderPoints`, `Wins`, `Draws` and `Losses` (new properties; a plugin that builds a `GuildData`
  keeps compiling, and a new guild starts at the ladder points of `Game:Guild:LadderStart`).

## Yang tables and the yang limit: `IDropProvider`, `YangLimit`, `PartyData`

- `IDropProvider` (`Pallasite.Game.Services`, the server's project) changed: `CalculateDropPercentages` returns `(deltaPercentage, dropRange, yangDelta)` (the third is the kill's chance without the server rate of the items, for an item number 1 in a table, which is yang); `CalculateCommonDropItems`, `CalculateDropItemGroupItems` and `CalculateEtcDropItems` take `(delta, yangDelta, range)`; new `TableYangAmount(uint)` (the amount of a yang entry of a table after the server's yang rate). A plugin that implements or calls them recompiles and passes the new values.
- A plugin that gives yang to a character (not a refund of what it took) must ask the one rule of the limit, `YangLimit.Refuses(current, final)` (`internal` in the server: a plugin without access checks the same: a character ends below 2,000,000,000 and one at or above it gains nothing more), or the character can pass what the shops, trades and quests refuse.
- `PartyData` keeps the pace of role changes (one a second per leader) in internal members, `RoleChangeIntervalMs` and `RoleChangedAtMs`: nothing public changed.

## Storage lock (S2-60): `IRedisStore.SetIfAbsentAsync`

`IRedisStore` gained `ValueTask<bool> SetIfAbsentAsync(string key, object item, TimeSpan expiry)`: it sets the key only if it does not exist, with an expiry, and says whether it did (the storage lock of an account across cores). A plugin that implements `IRedisStore` adds it (`SET key value NX PX` on a real store). The enum `MoveReason` gained `StackSplit = 21`.

## Founding a guild at the guild manager: `IGuildManager`

- `IGuildManager` gained `ReserveGuildAsync`, `CompleteFoundingAsync` and `AbandonGuildAsync` (three new members on an
  interface a plugin may implement). A guild is reserved first (name and ranks, no member), and the founder is added
  together with the fee by the write unit, so the fee and the guild are written or lost together. `CreateGuildAsync`
  (used by `/makeguild`) is unchanged.

## Player language (PR 253)

The default of `GameConnection.Locale` goes from `en` to `pt` (it is set at login from the account, `Game:DefaultLanguage` when it never chose one), and the `/locale` command is gone: `/language pt|en` replaces it and is kept with the account.

## Management API (ADR-007): `ISanctionService`

- `ISanctionService.ApplyAsync` and `LiftAsync` gained the optional parameter `Guid? commandId`, **before** the `CancellationToken` (which is
  still the last one). The same `commandId` returns the same sanction, or `true` again, without repeating the effect. Whoever passes the
  token by position has to pass it by name (`token: ct`).
- New member on the interface: `ISanctionService.FindByCommandAsync(Guid commandId, CancellationToken)`, which returns the sanction given or
  lifted by that command, or null. Whoever implements the interface has to add it.
- `ApplyAsync` throws `KeyNotFoundException` for an account that does not exist (it used to fail with a `DbUpdateException`).

- `AccountData` gained `EmailConfirmed` (default `true`) and `DeletionDueAt`.
- New service `IStaffAccounts` (`CorePluginAPI`): the game server provides it, the auth server asks it.

## Persistent quest state (QM-03)

`QuestState` becomes `sealed`: a plugin that extended it no longer compiles. It is no longer an empty class: it has a state name and integer
flags (`SetName`, `TryTransition`, `GetFlag`, `SetFlag`, `AddFlag`...), and `QuestStateData` is new. `QuestState` gains a constructor
`(string questId, QuestFlagBudget? budget = null)`; the parameterless one stays and gives a state that is not saved. `QuestAttribute` gains the
id (`[Quest("sino_01")]`) and `Aliases`; without an id the quest works and its state only lives in the session. `IQuestManager` gains
`InitializePlayer(IPlayerEntity, IReadOnlyCollection<QuestStateData>?)` with a default implementation (whoever implements the interface does
not have to change). `WriteBehindQueue.SaveQuestState` and `IQuestStateRepository` are new; the tables `PlayerQuests` and `PlayerQuestFlags`
(migration `AddPlayerQuests`) arrive on SQLite, MySQL and PostgreSQL. See `docs/design/quests/persistent-state.md`.

## Trades between players

No binary break. `EAntiFlags.GIVE` (`1 << 13`) now exists in `CorePluginAPI`: an item with this flag does not go into the trade window.
The packets CG 0x1B (`ExchangeRequest`) and GC 0x2A (`ExchangeReply`) are now defined. `PlayerEntity.IsHeld` now includes items with a
write in flight (use, drop, sell, place): a plugin that moves or deletes items outside those flows should ask `IsHeld` first.

## Item upgrading

No binary break. An item handed to the blacksmiths 20016, 20044, 20045, 20046 and 20091 opens the upgrade window and no longer reaches
the quests' hand-over event, even when upgrading is turned off. The packets CG 0x60 (`RefineRequest`) and GC 0x77
(`RefineInformation`) are now defined.

## Headers 0xF6 and 0xF7 reserved for the cipher (ADR-005)

The headers `0xF6` (`CipherHello`, client to server) and `0xF7` (`CipherAccept`, server to client) belong to the negotiation of the
connection cipher and are registered on the auth and game servers. A plugin that registers a packet with one of these headers no longer
receives it: the server handles them before any handler (with the cipher `Off`, `0xF6` closes the connection like an unknown header). If
your plugin uses one of them, change the header. No signature changes in `CorePluginAPI`.

## Experience donated to the guild

`IGuildManager.AddExperienceAsync(spenderId, guildId, amount)` now takes the guild id and returns `Task<uint>` (the experience the guild
took) instead of `Task<GuildData>`. If the transaction fails to commit it throws `WriteOutcomeUnknownException`. The guild takes only what
fits up to the maximum level and the caller charges only that; a player without a guild gives 0. For the guild data afterwards, use
`GetGuildByIdAsync`. Reading and writing are one transaction, so two donations at the same time both count.

## Character session number (ADR-003)

The database only accepts the writes of a character that come from the last session that selected it, with one core or several. The
column `Players.SessionNumber` (migration `AddPlayerSessionNumber`) goes up by one on each character selection and nothing else changes it.
**Update all cores at the same time, with the server stopped:** do not start a new core next to an old one.

- `IPlayerManager.BeginSessionAsync(uint)` and `IDbPlayerRepository.BeginSessionAsync(uint)` are new: whoever implements these interfaces
  has to add them. Only `SelectGameCharacterHandler` calls them, before it reads the character.
- `IPlayerFactory.CreatePlayerAsync` gains the optional parameter `sessionNumber`: the old binary no longer finds the method. `PlayerEntity`
  gains the same optional parameter at the end of the constructor.
- `WriteBehindQueue`: every `Save*`/`Delete*` gains the optional parameter `PlayerSession? session` (same warning: old binary).
  `PlayerSession` is new, a `scoped` service: `PlayerEntity` binds it to its scope, and `ItemRepository`, `DbPlayerRepository` and
  `QuickSlotBar` use the one of the scope where they were created. Whoever writes without a session (a GM command, a plugin) is treated as
  the last session of that player on this core, or as session 0 if the player is not here, and session 0 only passes on a character that was
  never selected. The commands `/item`, `/give` and `/fullset` only act on players of this core, so they do not change.
- The event `WriteBehindQueue.PlayerDeadLettered` goes from `Action<uint>` to `Action<uint, long>` (player and session number), and
  `ForgetDeadLetter(uint)` to `ForgetDeadLetter(uint, long = 0)`. There is a new event, `SessionSuperseded`, for the session whose write
  was refused because a more recent selection exists.
- A write from an old session throws `DeadLetterException` to whoever waits for the commit (nothing was written, it is safe to undo in
  memory), and the session is disconnected without saving. If the connection to the database drops during a commit and the retry is
  refused, it throws the new `WriteOutcomeUnknownException`: it is not known whether the first attempt was written, so whoever undoes in
  memory when it catches `DeadLetterException` (the item pick-up, for example) does not catch it and the item stays held.
- A `Teleport` called inside `PlayerEntity.BeginWriteUnit` no longer takes the unit into the exit save.

## No break, but behavior changes

These PRs do not force a change of code or a recompile, but a plugin that depends on the old behavior sees the difference.

- **S1-141: a single exit from the world per player.** `IWorld.DespawnPlayerAsync` runs once per player: whoever calls it again gets the
  same `Task`, which ends with the player saved and off the map. A player that is not in the world (still loading, for example) is not
  saved. If the save fails, the player leaves the map anyway, the connection is closed and the `Task` ends with the exception.
- **Warp: save first, travel after.** `IPlayerEntity.Teleport` (and `Move` to outside the map) no longer changes `PositionX`/`PositionY`:
  the player stays where they are seen until they leave the world, and what is saved is the destination. The `Warp` packet is only sent
  after everything is in the database; if the save fails, the session closes without a `Warp`. A second warp while the first is running is
  ignored. `IGameConnection.WarpPending` is only `true` during that send. What a quest or a plugin gives to or takes from the player after
  `Teleport` may not be saved: make those changes before calling it.
- **#187: speeds as in the original.** The base movement speed of a player goes from 150 to 100, like the original's player movement speed: the
  client walks at 100/100 and not at 150/100. The `MOV_SPEED`/`ATTACK_SPEED` bonuses add up in points (+10 gives 110) instead of being a
  percentage of the base.
  - The constant `PlayerConstants.DEFAULT_MOVEMENT_SPEED` becomes 100. A plugin compiled against the old version keeps seeing 150 (it is a
    `const`, copied into the plugin) until it is recompiled.
- **#176: `GetPoint` of the speeds without a cap.** `IPlayerEntity.GetPoint(EPoint.ATTACK_SPEED)` and `GetPoint(EPoint.MOVE_SPEED)` return
  the whole sum, like the original's point reads. The capped value (170 for attack, 200 for movement) sent to the client is in
  `AttackSpeed`/`MovementSpeed`. A plugin that read `GetPoint` as the effective speed now uses those properties.
- **#157: unique names in the database, ignoring case.**
  - There is a new type, `Pallasite.API.NameInUseException`.
  - `IGuildManager.CreateGuildAsync` throws it when another guild has the same name ignoring case (a creation race that the database
    refused). The same goes for the server's `IPlayerManager.CreateAsync`.
  - The migration `UniqueNamesIgnoreCase` renames names that were already duplicated to `name~id` and keeps the lowest id. Whoever kept an
    old name outside the database sees the new name.
- **#152: packet strings in Windows-1252.** All packet strings (and `WriteString` and `ReadNullTerminatedString` of `Pallasite.Networking`)
  go from ASCII to cp1252, the client's code page: "olá" no longer arrives as "ol?". A char that cp1252 does not have goes as '?'.
  `IGuildManager.GetGuildByNameAsync` now ignores case on every provider (MySQL already did through its collation; SQLite and Postgres did not).
- **#90: bytes on the wire of `ServerStatusPacket` (0xD2).** The first field (`Size`) now carries the number of channels, like the original
  (`IsCount = true`), and not the size of the packet. The source does not change, because `Size` is still calculated. Whoever read or built
  these bytes by hand now sees another value.
- **#8: toggle skills.** `IPlayerSkills.UseActiveSkill` on a toggle skill that is already active turns it off with no SP cost and no
  cooldown. Before, it cast it again and never spent SP. It also returns `false` when the skill cannot be paid for or when the buff would
  give nothing, and in that case it spends no SP.

## Saves through the write-behind queue: skills and quick bar

- `IPlayerSkills.PersistAsync()` was replaced by `void Save()`: it queues a copy of each skill, with no I/O, and inside a write unit it
  saves with it. Whoever called `await Skills.PersistAsync()` calls `Skills.Save()`.
- `IQuickSlotBar.PersistAsync()` keeps its signature, but no longer uses the cache or a player `DbContext`: it queues the bar and ends when it
  is saved, or throws `DeadLetterException` if the database refused it. `LoadAsync` always reads from the database; the key
  `player:quickbar:{id}` is no longer read and can be deleted from Redis.
- `Skill.Clone()` is new (no break). `IDbPlayerSkillsRepository.SavePlayerSkillAsync` was removed: save with `WriteBehindQueue.SaveSkill`.

## #203 (S1-137): generic name for the stone entity type

- Member 2 of the enum `EEntityType` went from `METIN_STONE` to `STONE`. The numeric value does not change, nor do the bytes of the packets.
- **Plugins:** in source, replace the old name with `EEntityType.STONE`. A plugin already compiled that only uses the enum member keeps
  working, because it stores the value and not the name. Whoever uses the name as text (`Enum.Parse`, `ToString()`, configuration) has to
  change it there too: it is not a compile error and only fails at runtime.

## S2-26: minimum client version

- **`IAuthConnection`** gained the property `Version? ClientVersion { get; set; }`: the version that one of our clients sends before login,
  or null for the original client. A plugin that implements `IAuthConnection` has to add it.
- No break, but behavior changes: `AuthConnection` refuses the `LoginRequest` of a version below `Hosting:MinClientVersion` before any
  handler, including the handler of a plugin that replaces `LoginRequestHandler`.

## #177: alignment (rank)

- New members on `IPlayerEntity`: `Alignment` (`int`, the internal value, between −200000 and 200000) and `AddAlignment(int amount)`.
  Whoever implements the interface has to add them.
- New property `PlayerData.Alignment` (`int`).
- New extension `PlayerExtensions.ShownAlignment()`, which returns the value the client sees (a tenth of the internal one).

## #169 (S1-10): expiry of the party invite

- `TryAddPendingInvite` gained `out long invite`, which identifies the invite. `IPartyManager` gained
  `ExpireInvite(inviteeId, leaderId, invite)`. It is the timer of that invite: it removes the invite when it is 10 s old and returns
  `TimeSpan.Zero`; when it is newer, it returns the time that is left; when it no longer exists (answered, logout or replaced by a new
  invite), it returns `null`.
- The constructor of `PartyInviteHandler` gained the `EventSystem`.
- **Behavior changes:** the party messages go to Portuguese, with the prefix `<Grupo>`. An invite with no answer warns the leader at 10 s,
  as in the original.
- **Plugins:** whoever implements `IPartyManager` adds `ExpireInvite` and the `out` of `TryAddPendingInvite`; whoever calls it passes the `out`.

## #185 (S2-04): bow and skill range

- `IPlayerSkills.UseActiveSkill` gained the optional parameter `IEntity? target = null`, the target of the skill. With it, a skill with
  `TargetRange` is refused (at no cost) when the target is at `TargetRange + 50` or more, as in the original. The source compiles without
  changes, but a compiled plugin has to be recompiled.
- `IEquipment` gained `Arrow` (slot 9, `EquipmentSlot.ARROW`).
- **Behavior changes:** `GetWearSlot` returns `EquipmentSlot.ARROW` for an item with the wear flag `ARROW`. Before, arrows could not be worn.
- There is a new packet, `AddProjectilePacket` (0x45, `HEADER_GC_ADD_FLY_TARGETING`).
- **Plugins:** whoever implements `IEquipment` adds `Arrow`.

## #162 (SB-04): packets in the `Pallasite.Protocol` library

The packets, the serializer and the types the packets carry moved to a new assembly, `Pallasite.Protocol`
(`src/Libraries/Pallasite.Protocol`), which the server and the clients share. **The namespaces do not change** and neither do the bytes of
each packet.

- **Left the `CorePluginAPI` assembly:**
  - the game packets (`Pallasite.API.Packets` and sub-namespaces, `Pallasite.Game.Packets.General`);
  - `PlayerConstants` and `GuildConstants`;
  - `WhisperType`;
  - these enums of `Pallasite.API.Game.Types.*`: `WindowType`, `EPlayerClassGendered`, `CharacterMovementType`, `ENameChangeStatus`,
    `EEmpire`, `ChatMessageType`, `EServerStatus`, `EPhase`, `GuildRankPermissions`, `ESkill`, `ESkillGroup`, `ESkillLevel`,
    `ESkillMasterType`, `EEntityType`, `ESpawnStateFlags`, `EPvpMode`, `EDamageFlags`.
- **Left other assemblies:**
  - the login packets (`Pallasite.Auth.Packets`) left `Pallasite.Auth.Server`;
  - `GcHandshake`, `GcPhase` (`Pallasite.Core.Packets`) and `Xtea` (`Pallasite.Core.Utils`) left `Core`.
- **The assembly `Core.Networking` became `Pallasite.Protocol`** (namespace `Pallasite.Networking`, unchanged). The generator went from
  `Core.Networking.Generators` to `Pallasite.Protocol.Generators`.
- **Plugins:** the source compiles without changes, because `CorePluginAPI` references `Pallasite.Protocol`. A compiled plugin has to be
  recompiled (the types changed assembly), and whoever references DLLs by hand adds `Pallasite.Protocol.dll`.
- **Outside `CorePluginAPI`:** `IPacketLocationProvider` (in `Core`) gained `GetPacketTypes(EDirection)`. The packets of each server now come
  from `ProtocolPackets` and not from scanning the assemblies; `GetPacketAssemblies()` stays for the handlers only.

## #167 (S2-07): guild invites with a deadline

- `IGuildManager.TrackInvite` now returns `bool`: `false` when the guild already has a live invite for the player (nothing changes).
- `IGuildManager.ClearInvite(inviteeId)` becomes `ClearInvite(inviteeId, guildId)`: there is one invite per guild and per player, as in the
  original.
- `IGuildManager.AddMemberAsync` now returns `Task<bool>`: `false` when the guild is full (counted in the same transaction as the write,
  with the guild row locked) or no longer exists; nothing changes in that case.
- **Behavior changes:** `GetPendingInvite` no longer finds an invite older than `GuildConstants.INVITE_TIMEOUT` (10 s, a new constant).
- **Plugins:** whoever implements `IGuildManager` adjusts the three methods; whoever calls `ClearInvite` passes the guild; whoever calls
  `AddMemberAsync` handles the `false` (guild full).

## #137 (F2-04): sash in slot 21

- `IEquipment` gained `Sash` (slot 21, `EquipmentSlot.COSTUME_SASH`).
- **Behavior changes:** the 5th part of `Parts()` (the appearance others see) is no longer always 0. With a sash worn it is the vnum − 85000,
  plus 1000 from 19 % absorption.
- **Plugins:** whoever implements `IEquipment` adds `Sash`.

## #133 (F2-05): duration of costumes

- New values in `ELimitType`: `PCBANG` 6, `REAL_TIME` 7, `REAL_TIME_START_FIRST_USE` 8 and `TIMER_BASED_ON_WEAR` 9, as in the original's
  item limits.
- **Behavior changes:** an item with `REAL_TIME` or `REAL_TIME_START_FIRST_USE` in its proto now has a duration. The server writes the end
  in socket 0 (in unix seconds) and the number of uses in socket 1. After the end it deletes the item by itself, in the inventory or on
  the body.
- **Plugins:** a plugin that uses sockets 0 and 1 of these items for something else loses those values. `TIMER_BASED_ON_WEAR` is not handled yet.

## #126 (F2-05): body, hair and weapon costumes

- `IEquipment` gained `CostumeWeapon` (slot 22, `EquipmentSlot.COSTUME_WEAPON`).
- The extension `ItemInstance?.GetHairPartOffsetForClient(EPlayerClass)` and the class `ItemConstants` (with the `HairPartIdOffsets`) are
  gone. The costume's hair is now the shape from the proto's VALUE3, as in the original, and is kept in `PlayerData.HairPart`.
- New: `IPlayerEntity.Parts()` (an extension in `PlayerExtensions`), with the appearance others see: the body costume over the armor, the
  weapon costume over the weapon and the hair by shape.
- New values in the enums: `EItemSubtype` (2 to 4), `ELimitType` (2 to 5) and `EItemType` (`ROD` 13, `PICK` 24).
- **Plugins:** whoever implements `IEquipment` adds `CostumeWeapon`. Whoever used `GetHairPartOffsetForClient` reads `Player.HairPart` or
  `Parts()[3]`.

## #115 (S1-39): `CalculateAttackDamage` and `GetHitRate` removed

- `IPlayerEntity` lost `CalculateAttackDamage(uint)` and `GetHitRate()`. No code called them, and the formulas were not the original's.
  The attack grade is in `GetPoint(EPoint.ATTACK_GRADE)`, calculated per job as in the original.
- `Job.AttackStatus` now comes configured in the defaults: ST, DX, ST and IQ for warrior, ninja, sura and shaman.
- **Plugins:** whoever called one of these methods uses `GetPoint(EPoint.ATTACK_GRADE)`. The mocks of `IPlayerEntity` no longer configure them.

## #105: sessions per core

- `IRedisStore` (and with it `ICacheManager`) gained two overloads:
  - `SetAsync(string key, object item, TimeSpan expiry)`, which writes the value and the TTL in one command (Redis `SET` with an expiry);
  - `DelIfEqualsAsync(string key, object value, string dependentKey, object dependentValue)`, which in one step, and only while `key` has
    `value`, deletes it and also deletes `dependentKey` if it has `dependentValue`. It returns 0 if the first does not match, 1 if only
    it was deleted and 2 if both were.
- **Whoever implements `IRedisStore` or `ICacheManager`:** add both, with the same JSON comparison as `ExpireIfEqualsAsync` of #100.
- **Mocks:** a substitute returns 0 on the new `DelIfEqualsAsync` overload and `null` on `SetAsync` with a TTL. If the test needs the
  effect, configure them.

## #102: `IEntity.NearbyEntities` without boxing

- `IEntity.NearbyEntities` went from `IReadOnlyCollection<IEntity>` to `NearbyEntityList`, a `readonly struct` that also implements
  `IReadOnlyCollection<IEntity>`. `foreach` uses the struct enumerator of the list and no longer allocates.
- **Compiled plugins:** recompile. The return type of the getter changed, so the old binary does not find it.
- **Source:** `foreach`, `Count`, `Contains` and LINQ keep working. Assigning the value to an `IReadOnlyCollection<IEntity>` variable also
  compiles, with boxing. What only makes sense with a class no longer compiles:
  - comparing with `null` (`NearbyEntities == null`);
  - using `??`;
  - `as` or a cast to a class (`as List<IEntity>`, `(List<IEntity>)NearbyEntities`).
- **Mocks (NSubstitute):** `entity.NearbyEntities.Returns(new NearbyEntityList(list))`, where `list` is a `List<IEntity>`.

## #100: compare-and-act on the cache

- `IRedisStore` gained two members, `ExpireIfEqualsAsync(string key, object value, TimeSpan expiry)` and
  `DelIfEqualsAsync(string key, object value)`. They are also on `ICacheManager`, which inherits from `IRedisStore`.
- **Whoever implements `IRedisStore` or `ICacheManager`** (own stores, test decorators):
  - add both members;
  - compare the value the way `SetAsync` writes it (in JSON);
  - do the comparison and the action in one step;
  - return 1 when the action is done and 0 when it is not.
- **Mocks:** a substitute returns 0 by default, which reads as "the key was not the expected one". If the test needs the key to be deleted
  or renewed, configure these two members.

## #98: inventory in one query

- `IItemRepository.GetItemIdsForPlayerAsync(uint, WindowType)`, which returned `Task<IEnumerable<Guid>>`, was replaced by
  `GetItemsForPlayerAsync(uint, WindowType)`, which returns `Task<IReadOnlyList<ItemInstance>>`: the rows of the window in one query.
- Removed:
  - the extension `GetItemsAsync(ICacheManager, uint player, WindowType)`, which read item by item from the cache;
  - `ItemExtensions.ItemListKey`, added in #88. The cached list `items:<player>:<window>` no longer exists.
- **Migration:** call `itemRepository.GetItemsForPlayerAsync(playerId, window)`. Whoever implements `IItemRepository` implements this
  method instead of the old one.

## #95: the tick only deletes the item cache

- The extension `ItemInstance.CacheAsync(ICacheManager)`, added in #43, was removed. The tick no longer writes `item:<id>` (it only deletes
  it), and the write-behind queue writes it after the commit.
- **Migration:** do not write `item:<id>` from a plugin. After changing an item, use the persistence extensions (which delete the entry) or
  the queue.

## #81: selling in quantity

- `IShop.SellAsync(IPlayerEntity player, byte position)` gained `byte count = 0`. Recompile. Whoever implements `IShop` adds the parameter.
- New value in the enum: `EPoint.GOLD_DOUBLE_BONUS = 84`.

## #79: quest dialogues

- New members:
  - `IPlayerEntity.TakeItemAsync(ItemInstance item, byte count)`, which returns `Task<bool>`;
  - `IQuest.Cancel()`.
- Whoever implements these interfaces adds them.

## #75: quest engine

- `IQuest.Answer(byte answer)` now returns `bool` instead of `void`. Recompile. Whoever implements `IQuest` returns whether the answer was
  accepted.
- New packet `ScriptButton` (0x42, incoming).

## #74: item sockets and bonuses

- `ItemInstance` gained:
  - `Sockets`, an `int[]` with `SOCKET_COUNT = 3` positions;
  - `Attributes`, an `ItemAttribute[]` with `ATTRIBUTE_COUNT = 7` positions;
  - the type `ItemAttribute(byte Type, short Value)`.
- **Packet types:**
  - `SetItem.Sockets` and `ShopItem.Sockets` went from `uint[]` to `int[]`;
  - `ItemBonus.Value` went from `ushort` to `short`.
- The bytes on the wire do not change, but the code that fills these fields has to use the new types.

## #77: guild and shop packets

- `GuildMemberAddPacket` no longer has `Sequence = true`, and the field `Unused` went from `byte` to `ushort`.
- `ShopItem.Price` went from `ulong` to `uint`, as in the client.
- `GuildNewsAddPacket` gained `SubHeaderOffset`.

## #71: shop sub-packets

- The sub-header of `ShopNoSpaceLeft` and `ShopNotEnoughMoney` moved to offset 1. In both, `Size` is now calculated (`GetSize()`) and has no
  setter.
- **Migration:** do not assign `Size`.

## #68: `ItemDrop` with `Won`

- `ItemDrop` gained `Won` (`uint`) in field 3, and `Count` moved to field 4. The order of the fields changed: an initializer by name still
  compiles, but code that builds this packet should be reviewed.

## #66: asynchronous gold drop

- `IPlayerEntity.DropGold(uint)` became `Task DropGoldAsync(uint)`.
- **Migration:** `await player.DropGoldAsync(amount)`.

## #56

- New member `IPlayerEntity.RecalculateMaxHpSp()`.

## #43: atomic sale

- New member `IItemRepository.SaveItemToDatabaseAsync(ItemInstance)`.
- The `PersistAsync` of items restores the owner, the window and the position when the save fails.

## #41: HP and SP per level

- In `Job`, the fields `HpPerLevel` and `SpPerLevel` were split into `HpPerLevelMin`/`HpPerLevelMax` and
  `SpPerLevelMin`/`SpPerLevelMax`.
- `PlayerData` gained `RandomHp` and `RandomSp`.

## #39: write-behind

- `IItemRepository.DeleteItemAsync(Guid id)` became `DeleteItemAsync(ItemInstance item)`.
- `PlayerData` gained `Clone()`.

## #38: shop visitors

- `IShop.Visitors` went from `List<IPlayerEntity>` to `IReadOnlyCollection<IPlayerEntity>`.
- **Migration:** do not add or remove entries from outside the shop.

## #37: time and ownership of drops

- `IMap.AddGroundItem(...)` gained `TimeSpan? lifetime = null`. Recompile. Whoever implements `IMap` adds the parameter.

## #32 and #26: handler phases

- These are additions only: `PacketPhaseAttribute(params EPhase[])` and, later, its property `IgnoredIn`.
- **Behavior change:** a plugin handler without `[PacketPhase]` inherits the phases of the handler it replaces. If it replaces none, it only
  runs in the `GAME` phase. A handler for another phase (login, selection) has to declare the attribute.

## #27: delay to join a guild

- New member `IGuildManager.GetJoinPenaltyAsync(uint playerId, CancellationToken)`, which returns `GuildJoinPenalty`.

## #23

- `IWorld.RemovePlayer(IPlayerEntity)` was removed.
- **Migration:** `await world.DespawnPlayerAsync(player)`.

## #22: pick up items only once

- New members `IGroundItem.TryClaim()` and `IGroundItem.ReleaseClaim()`.

## #21: guild news

- `IGuildManager.DeleteNewsAsync(guildId, newsId, token)` gained `uint? authorId` before the token.

## #19: IP of the token

- New member `IConnection.RemoteIpAddress`, of type `IPAddress`.

## #15: guild leadership

- `IGuildManager.SetLeaderAsync(uint playerId, bool toggle, ...)` became `Task<bool> SetLeaderAsync(uint guildId, uint playerId, bool toggle, ...)`.

## #13: session token

- New members `IGameConnection.SessionKey` (`uint`) and `IGameConnection.WarpPending` (`bool`).
- `TokenLogin` now implements `ISensitivePacket`, and `ToString` no longer shows the user and the key.

## #10: delete items by instance

- `IItemRepository.DeletePlayerItemAsync(uint playerId, uint itemId)` and the extension with the same name were removed.
- **Migration:** `DeleteItemAsync`, which since #39 takes the `ItemInstance`.

## #9: party rules

- `IPartyManager` was redone. These members are gone:
  - `CreateParty`;
  - `AddMember`;
  - `RemoveMember(uint)`;
  - `SetDistributeMode`;
  - `SetPendingInvite`;
  - `GetPendingInvite`;
  - `ClearPendingInvite`.
- These came in:
  - `Join(leaderId, leaderName, guestId, guestName, out bool created)`;
  - `RemoveMember(PartyData, uint)`, which returns `(Before, Disbanded)`;
  - `TryAddPendingInvite`;
  - `TakePendingInvite`;
  - `ClearPendingInvites`.
- **`PartyData`:**
  - lost `Id`;
  - `LeaderId` became `init`;
  - `MemberIds` was replaced by `Members`, of type `IReadOnlyList<PartyMember>`;
  - gained `MaxMembers = 8`.

## Item and yang movement log (S2-48)

Nothing that existed stops compiling: `MoveScope` and `MoveReason` (`Pallasite.API.Core.Models`) are new. A plugin that gives, takes or
changes items or yang outside the server's own flows (shop, trade, quest, GM command, refine...) should open
`using var _ = MoveScope.Begin(MoveReason.X);` where the flow starts; without it the change is still written, but with reason 0
(`Unspecified`) and a warning in the log. The commands of a plugin already run in a scope: `GmCommand`, or `PlayerCommand` for those marked
`[CommandNoPermission]`.

Additions of the same item, not breaking: `MoveReason.PrivateShop` (22, a sale in a private shop), `EAntiFlags.MYSHOP` (bit 16: the item cannot be sold in a private shop), `MoveReason.PlayerCommand`, `MoveScope.BeginWithLines` (a reason that is usually written as a
total, but with one line per change and the item id) and `ItemInstance.SplitFrom` (in memory only). See `docs/design/items/item-history.md`.

## Guild in memory on the player (S2-32)

`IPlayerEntity` gained `GuildData? Guild`, the guild as read at login and refreshed when it changes. A class that implements `IPlayerEntity` outside the server must add it; nothing else changes.

## Bans in the rankings

`ISanctionService` has a new member, `BannedAmongAsync(accountIds, token)`: only a plugin that implements the interface stops compiling.

## Party roles (BAL-13)

`IPartyManager` gained `SetAttacker(PartyData party, uint memberId, bool give, int maxAttackers)` (a class that implements the interface must add it), with the new enum `PartyRoleResult` (`Pallasite.API.Game.Party`). `PartyData` gained `Attackers` (the members the leader gave the attacker role; replaced under the manager's lock, never changed in place).

## Party roles, six of them (CG-19)

`IPartyManager.SetAttacker` is replaced by `SetRole(PartyData party, uint memberId, byte role, bool give, int leadership, out byte changed)`: a class that implements the interface must change it. `PartyData` gained `Roles` (a list of the new `PartyRoleHolder(MemberId, Role)`); `Attackers` is now read only (a copy of the members whose role is 2). `PartyRoleResult` gained `Locked`, `HasRole` and `TotalFull`. A plugin that reads `Attackers` keeps working; one that sets it must set `Roles`.

## Sorting the bag (S2-67)

Not breaking: `MoveReason.BagSorted` (25) is new and is on the `EconomyMeter.IsMoveOnly` list, so a sort never counts in the economy totals. A plugin that switches on every `MoveReason` should handle it like `StackMerged`.

## Boxes with prizes (S2-68)

Not breaking: `MoveReason.BoxOpened` (32) is new; it counts in the economy totals (the prizes are made by the box). A plugin that switches on every `MoveReason` should handle it.

Not breaking: `IGuildSync` has a new member `AnnounceExpelledAsync(guildId, playerId, guildName)` with a default body that only refreshes the player, so a class that implements the interface keeps compiling.

## The skills of the monsters

Not breaking: `ISkillManager.GetMonsterSkill(int number)` and `IAnimationManager.GetSpecialBlow(uint monsterId, int slot)` are new members with a default body (null), so a class that implements the interfaces keeps compiling. `SkillData` gained `Number` (the row's number: the same as `Id` for the players' skills, above 255 for the monsters', whose `Id` stays `ESkill.UNKNOWN`). A row of `skilltable.txt` with a number above 255 was refused with a warning before; it now loads and `GetSkill` does not return it.

## Points of the arena (AR-07)

Breaking only for a plugin compiled against the old contract (the constructors have one more optional parameter; the source compiles as it is): `MatchEnded` has a new last parameter `Fought` (default `true`: false when the match ended before the first round began), and `MatchStartResult` has a new last parameter `Number` (default 0: the number of the match that started, the one `MatchEnded` carries). A plugin that only reads them is not affected: recompile it.

## The horse (piece 2a)

`IPlayerEntity` gained `uint MountVnum { get; }` (the horse the player rides, 0 on foot). A class that implements `IPlayerEntity` outside the server must add it; `PlayerData` gained the `Horse...` members (new, with defaults).

## Notices to our client (the frame 0xEF)

Not breaking: `IPlayerEntity.NoticesAsked` is a new member with a default body (false), `PlayerExtensions.SendNotice(player, notice)` is new (sends the `Notice` frame only to a client that asked for notices, returns whether it did), and `PlayerAskedNotices(Player)` is a new fact event (`IOn<PlayerAskedNotices>`, raised once after a login or a warp when the client asks): a feature sends the state of what it owns there. A quest id may no longer start with `_`: those ids are the server's own rows (breaking only for a plugin quest that used one).

## The arena's state for notices (kind 3)

Not breaking: `IArenaMatches.ViewOf(playerId)` is a new member with a default body (null) and returns an `ArenaMatchView` (round, rounds won by the player's team and by the other, how many rounds, whether it is over). The arena feature uses it to tell the client where it stands; the "called" chat line no longer names a command.

## Names of the data files, and numbers in texts

Breaking only for code that reads `item_proto` or `mob_proto` itself with the models: `ItemData.Name` and `TranslatedName`, and `MonsterData.Name` and `TranslatedName`, are read one byte to one char (ISO-8859-1) instead of EUC-KR and ASCII; the game decodes `Name` as EUC-KR (the internal name that the drop files use; for monsters it was ASCII, and nothing looks a monster up by it) and `TranslatedName` with `Game:Data:NameEncoding` (`IItemManager` and `IMonsterManager` give the decoded names, nothing changes for a plugin that uses them). `Text.Format`, `Text.Line` and what is built on them write a whole number of 1000 or more with the separator of the language (`600.000`, `600,000`); `TextFormat` is the new class that does it.

## A refine that fails and keeps the item (the magic stone)

Not breaking: `MoveReason.UpgradeKept` (36) is new; it counts in the economy totals (the materials, the scroll and the yang of a failed refine are destroyed). A plugin that switches on every `MoveReason` should handle it. What did change: a refine that failed and lowered or kept the item (a blessing scroll, the magic stone, a scroll with its own chance) was logged as `UpgradeSuccess` (6) and is now logged as `UpgradeKept` (36), so a plugin or a report that counted those under 6 sees them under 36. `UpgradeSuccess` is only a success again, and `UpgradeFailed` (7) is still the item destroyed. `PlayerEntity.RefineAsync` has a new optional parameter `failed`; `RefineScrollKind` has the new member `Stone` (5), written `stone` in `refine_scrolls.txt`.

## The two special equipment places

`IEquipment` gained `Unique1` and `Unique2` (slots 7 and 8): a class that implements the interface must add them. `EItemType.UNIQUE` (16) is new, and a special item's `GetWearSlot` is now `EquipmentSlot.UNIQUE1` where it was null. `HasUniqueItemEquipped` now finds items, because the places exist. `AlignmentRules.FasterByKillItem` and `FasterByTimeItem` are gone: the numbers are `Game:Special:AlignmentByKillItem` and `AlignmentByTimeItem`.

## Effects of the special items (`Game:Special`)

Breaking for code and configuration that used the three fixed numbers of the special places: `SpecialItemsOptions.AlignmentByTimeItem`, `AlignmentByKillItem`, `DoubleDropItem` and `SpecialItemsOptions.IsValid` are removed (the options class is `GameOptions.Special`, `IOptions<GameOptions>`). They are now entries of `Game:Special:Kinds`: 70050 `RankByTime`, 70051 `RankByKill` and 70043 `DropChance`, used when the list is empty. The keys `Game:Special:AlignmentByTimeItem`, `AlignmentByKillItem` and `DoubleDropItem` in a configuration are ignored: the start logs a warning for each one and the server uses the entries. `SpecialItemsOptions.Problem()` (text of what is wrong, or null) replaces `IsValid`. The gloves no longer shrink the roll by an extra 50 or 100: they double the chance of the items once (see `docs/design/items/drop-rates.md`). `ItemManager.CreateItem` writes the end of a real-time special item in socket 2 (it took the first look of the player before). The effect list, `SpecialGains` and `IHasSpecialGains` are internal.

## Fishing

Not breaking: `MoveReason.Fished` (37) is new; it counts in the economy totals (the fish is made by the catch, the bait on the rod is used up in the same operation). A plugin that switches on every `MoveReason` value needs a case for it. The handler of `FishingAction` is now the server's own (`FishingHandler`), so a feature that took the packet through `AddPacketHandler` must pick another packet.

## Guild skills and the guild's spirit

Not breaking: `GuildData` has two new members, `SkillLevels` (six numbers, 0 to 7) and `Spirit` (`null` is full, the maximum of the guild's level), and `Guild` the matching columns (migration `AddGuildSkills` on the three providers). `MoveReason.GuildSpirit` (38) is new: yang that leaves the game, the refill of the spirit; a plugin that switches on every `MoveReason` should handle it. `WriteBehindQueue.FillGuildSpirit` is new. The packet `GuildSkillList` (GC 75, sub header 12) is new and is sent after the guild window's info. The client's guild skill, spirit and `gskillup` messages, ignored before, are handled now.

Breaking (source only): `GuildChargeGsp.Money` is renamed `GuildChargeGsp.Points`. The field carries the points of guild spirit the player asks for (the window shows points x 100 yang), not yang; the bytes on the wire are the same.

Breaking (behaviour): the core now handles `GuildUseSkill` (0x50/9) and `GuildChargeGsp` (0x50/12), which it ignored before. A plugin that registered a handler for either to give them a meaning of its own must choose other packets or take the two handlers out of the core.

Not breaking: `IGuildSync.AnnounceCastAsync` is new, with a default that only refreshes the members (`AnnounceChangedAsync`), and `GuildChangedMessage.Cast` is new (`null` for any other change). A cast announces itself with it instead of `AnnounceChangedAsync`.

## Mining

Not breaking: `MoveReason.Mined` (39) and `MoveReason.Smelted` (40) are new; both count in the economy totals (the ore is made on the ground; a smelting uses up ore, stone and yang and makes the refined ore in one operation). A plugin that switches on every `MoveReason` value needs a case for each. The packet `DigMotion` (GC 134) is new. An item of the type pickaxe worn as the weapon now makes the normal blow and the skills do nothing, as a fishing rod does.

## The Alchemist

Not breaking: `MoveReason.Dismantled` (43) is new (a piece destroyed and the fragments made, in one operation). A plugin that switches on every `MoveReason` value needs a case for it.

## The energy crystal

Not breaking: `MoveReason.Crystal` (44, the price of a crystal), `EPoint.ENERGY` (128) and `EItemType.BLEND` (27) are new. Two piles now join only when their sockets are equal, and items of the type `BLEND` stack with equal sockets that are not zero.

## Party and guild chat

Breaking: `IChatManager` has two new members, `PartyTalk` and `GuildTalkAsync`. A plugin that implements the interface adds them. A player's line is now "Name : text", with a space before the colon; a plugin that splits lines on ": " looks for " : ".

## Shouts stay in the kingdom

Breaking: `IChatManager.ShoutAsync` takes the speaker: `ShoutAsync(speaker, message)`. A plugin that implements or calls it passes the player who shouts. A shout between processes moved to the topic `chat:shout`.

## Guild land

Not breaking: `GuildData.HasLand` and `MoveReason.GuildLand` (48, the price of a plot, yang that leaves the game) are new, as are the packet `LandList` (GC 130), `WriteBehindQueue.ClaimGuildLand` and the table `GuildLands` (migration `AddGuildLands` on the three providers). A plugin that switches on every `MoveReason` value needs a case for it.
