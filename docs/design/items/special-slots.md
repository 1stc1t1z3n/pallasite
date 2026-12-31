# The two special equipment places

State: built. The rules come from the classic game; where a number is ours it says so.

## What goes in
- The two places are slots 7 and 8 of the equipment. They are equal: an item goes to the first if it is empty, otherwise to the second, whichever
  place the player pointed at. A third item, used from the bag, swaps with the second, which goes back to the bag. Dragging onto a full place is refused.
- An item needs the type "special item" (16) **and** the wear mark "special place". The old items that have the mark and no type, and the
  potions that have it, are not worn.
- Refused with a line: the same item as one already worn, or an item of the same **kind**. The kinds are lists written by the operator in
  `Game:Special:Kinds` (each with a `Name`, the `Items` and an optional effect); the shipped list is empty and means the classic kinds: the items below whose effect the
  public wikis state. That the experience rings are one kind, and the gloves another, is our choice. A list of the operator replaces them all (a full example is in
  `docs/guide/configuration/game.md`).
- Putting on is refused within 1.5 s (`Game:Special:PutOnAfterAttackMs`) of the player's own last attack or skill, and while transformed. Taking off is always allowed.
  Level, class, sex and the four stats are checked as for every item.

## What they do
- The bonus of a worn item is the item's own applies (the item data), as for every worn item. A rule of the server comes from the **effect** of its kind
  (`Game:Special:Kinds`, a name from a closed list and a percent where it has one). One place, `PlayerEntity.WornSpecialGains`, adds up what the two worn items
  give; it runs when the equipment changes, never on a kill or a hit.

With no list, these work (`Game:Special:ClassicItems`, on; off, an empty list means none):

| Item | Effect | From |
|---|---|---|
| 70050, 70051 | the rank recovers faster, by time and by kill | classic |
| 70043, 72004 to 72006, Thief's Gloves | the chance of the items doubled | public wiki, "Other Items" |
| 70005, 72001 to 72003, Experience Ring | 50 % more experience | public wiki, "Other Items" |
| 70003, Leader's Book | 30 % for the party, worn by its leader | public wiki, "Buch des Anführers" |
| 70006, 70047, 71005 to 71007, Language Ring | every kingdom is read, and reads the wearer (kingdom-languages.md) | the effect: the Language Ring page of the English and German wikis |
| 70012, Goddess Tear | a death by a monster takes half (`Game:Death:HalfLossItems`) | public wiki, "Goddess Tear"; another page says "at most 1 %", we keep the half |
| 70048, Fugitive's Cape | the rank shows as neutral (0 points) | public wiki, "Cloak of Secrecy" |
| 70040, Orc Stubbornness | the running stamina falls half as fast ([running-stamina.md](../characters/running-stamina.md)) | no public source |
| 70049, Lucy's Ring | at a death that takes items, the ring falls in place of them (`Game:Death:Items:GuardItems`) | public wiki, "Other Items" |

How it adds up. The ring multiplies what the timed bonuses, cut to `Game:Rates:TimedExpBonusCap` (100), and the kingdom's bonus (50) already make: 2.5 becomes 3.75, before the
limit of one kill. One timed bonus above the cap keeps its own and takes this further. The chance of the items is doubled once, whatever gives it (gloves, a bought status or
both). The start warns when a guard item in use can never fall at a death, as it would then guard at every one.

| Effect | Does | Where it works |
|---|---|---|
| `Experience` (Percent) | experience of a kill, each bonus on the result of the last: 50 % and 20 % give x1.8 | `ScaleExperience`, after the rate and the shop's bonus |
| `DropChance` | the chance of the items doubled, once (a bought status, the gloves or both) | `DropProvider.CalculateDropPercentages` |
| `YangChance` | the chance of yang doubled, up to 100 %, not the amount | `DropProvider.GoldDropPercent` |
| `ThirdHand` | the yang of a kill goes straight to the purse, in a party in the same parts as a pick-up ([party-yang.md](../social/party-yang.md)); a full purse leaves it on the ground | `MonsterEntity` gold piles |
| `RankByTime` / `RankByKill` | a negative rank recovers 12 a minute (not 6) / gains 1.4 a kill (not 0.7) | `AlignmentRules` |
| `LeaderBook` (Percent) | points of party experience, worn by the leader who shares the kill | `Entity.KillShares` |
| `MoveSpeed` (Percent) | movement speed points | `CalculateMovement` |
| `FishingBook` | the fish at a bite is told, and a place's `fishWithBook` list is used | `FishingService.HasBook` (`docs/design/items/fishing.md`) |
| `LoveFeather` | a pair's love points grow faster (no percent) | [marriage.md](../social/marriage.md) |
| `LoversPierce`, `LoversCritical`, `LoversExperience`, `LoversGuard`, `LoversAttack`, `LoversDefence` | the lovers' items of a married pair, against monsters; the numbers are `Game:Marriage:Tiers` | [marriage.md](../social/marriage.md) |
| `HideRank` | the rank shows as neutral to all; who may hit whom, whether a kill is a murder and the chance to be spared (the killer's too) go by the shown rank; what a death takes, the rank points lost and everything else by the real one; the real rank shows at once when the item is taken off or runs out | `PvpManager`, `PunishMurder` |
| `EmotionMask` | with such a kind in the list, every emotion asks for a worn item of it | `docs/design/social/emotions.md` |

  An unknown effect, a `Percent` where there is none (or none where it is needed) and an item in two kinds stop the start with a text that names the entry.
- A worn item of `Game:Death:HalfLossItems` (empty: the Goddess Tear) halves the experience a death takes (after the cap; not used up; the death text says the half).
- The **fishing book** is the effect `FishingBook` (a `Game:Special:Kinds` entry names its items). The **language ring** is the effect `LanguageRing` (kingdom-languages.md). Not built, because the feature behind it does not exist
  here: the **orc stubbornness** (running costs no stamina of the player; only the horse has stamina). Left out on purpose: the bone jewels, the event rings, the mount seals and the versions of today's official game.
- The effects of today's official game are not here. Items whose effect the classic data does not show, and the removable-gloves group item (10002), have
  no rule: `HasUniqueGroupItemEquipped` still answers no.

## Time
The clock of an item is written in its data (value 0 is the time, value 2 the clock):
- **Wearing time** (value 2 is 0, value 0 is minutes): the minutes left are in socket 2 and the seconds counted of the running minute in socket 1, written when the
  item is made. They count only while the item is worn and the player is in the game (on the tick, one second at a time, no allocation). The client
  gets the item again once a minute.
- **Real time** (value 2 is not 0, value 0 is seconds): the end is in socket 2, written when the item is made (drops, rewards, shops, the item commands: `ItemManager.CreateItem`); an item made before that rule gets it at the first look; it counts in the bag, worn, and offline.
  (Items of the other real-time kinds, with a limit of their own in the item data, keep the clock they already had.)
- The time travels with the item (sockets): trading, storing, selling or dropping it changes nothing.
- Saving: the row of a worn item on the wearing clock is queued every `Game:Special:SaveMinutes` (10) minutes and in the unit of the logout; not once a minute. A crash
  loses at most those minutes. Another session of the same character cannot write: the rows go with the session number.
- Ours, not the classic's: a line five minutes before the end (`Game:Special:WarnMinutes`) and a line at the end. The classic game says nothing.
- The end: the row is deleted first, then the item leaves the place or the bag, with the effect.

## Not done
- Items in the storage do not count their real time until they come out (the same as every item with a duration here).
- The item shop's "status" versions (a bought effect without an item) are a separate piece, as are the mounts and the lovers' items.
