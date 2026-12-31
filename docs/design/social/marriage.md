# Marriage (CG-10)

State: **M1 to M7 built**, and M8 with its guests (section 9, step 7). Author: `server-core-engineer`. The rules are those of the public player wikis ([German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat), [English wiki, Engagement Ring](https://en-wiki.metin2.gameforge.com/index.php/Engagement_Ring)). Where a
number or a rule is ours it says **our choice** and why. A rule with no public page says **no public source**.

**In short**
- Two characters ask at the Old Lady, get engaged, are taken to a private copy of a wedding map, and are married there by the Wedding Planner.
- A pair is **one row** (`Marriages`). Everything that costs something (yang, rings) goes in **one write unit** with that row.
- Love points are **computed** from the engagement day, the experience gained together (saved) and a feather worn right now.
- The six lovers' items are **effects of the special items** ([special-slots.md](../items/special-slots.md)). The Wedding Ring takes one partner to the other.
- The client needs a few packets and windows (section 5). Their numbers and bytes have **no public source** and come later (M9).

## 1. The states, and the ways between them

```
 (nothing) -- asks --> asked -- yes in 30 s --> engaged -- 5 s --> ceremony -- planner + yes in 30 s --> married
                         |  no / 30 s: nothing      |  hour over without a yes: row deleted               |
                         |                          +--- divorce (24 h after the wedding) ----------------+--> divorced
```

| State | Where it lives | What it is |
|---|---|---|
| **asked** | memory only, no row | One types the other's name at the Old Lady. The other has 30 s to answer. A logout or a restart ends it |
| **engaged** | row, `State` 1 | Costs paid, each holds a Wedding Ring. Engaged is also the state while the ceremony runs |
| **ceremony** | row, `State` 1, `CeremonyUntil` set, plus the copy | At most one hour. At the end the pair is married or the row is deleted |
| **married** | row, `State` 2, `MarriedAt` set | The same row |
| **divorced** | no row | The row goes in the same unit as the divorce costs |

### The conditions, read again for both at the last step

Every condition of a step is read **again, for both characters, at the moment the last answer arrives** (the partner's yes, the planner's yes, the
divorce's yes). What was true when the question was asked proves nothing. A condition that fails ends the step with a line to both and nothing is spent.
"Busy" below means `PlayerEntity.WhyNot` (trade, shop, storage, dialog) or a duel, a fight, an arena, a dungeon, a guild war.

| Step | Conditions (for both, unless it says one) | Costs, in one unit |
|---|---|---|
| **Engage** (the Old Lady) | online, alive, not busy, on her map, within 10 m of her; level 25 or more and at most 15 apart; same kingdom; in no row; no change of kingdom running; one Engagement Ring each; each wears an outfit of the list (section 6); **the asker** has the yang; she serves one couple at a time | the asker pays 1,000,000 yang; the two Engagement Rings go; each gets a Wedding Ring (cannot be traded, dropped or sold); the row is written |
| **Go to the ceremony** | both still engaged to each other, online, alive; a free copy; `CeremonyUntil` not over | none. After 5 s both are placed in the copy. A wedding map that is not configured closes the step before the 5 s |
| **Marry** (the Wedding Planner) | both in the copy; one types the partner's name; the partner is within 10 m of the planner and says yes in 30 s; still engaged to each other | none: the row becomes married |
| **Divorce together** (the village guardian) | at least 24 h since the wedding; both online, within 10 m of him; the partner says yes in 30 s | 500,000 yang from each; the rings stay in the bags; the row is deleted |
| **Divorce alone** | at least 24 h since the wedding; the partner may be offline or elsewhere | 1,000,000 yang from the one who asks; the rings stay; the row is deleted |

After a divorce all love points are gone with the row. A Wedding Ring left from it does nothing; the guardian takes it for nothing when asked. The two may engage again at once, with new Engagement Rings. No ring is needed to divorce (the [German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat) asks for none and says the rings stay in the inventory), so nobody is held for having lost one. A pair that never married may end the engagement 24 h after it was made (our choice: nobody waits for a wedding that cannot happen).
While a character is engaged or married, **no character of the account** may change kingdom.

**One unit.** The costs of a pair touch two characters, and the write unit that exists (`GrantAsync`) is one character's. Part M3 adds a **pair unit**:
the tick decides, changes memory, and queues one write that holds both characters' items and yang **and** the row, all or nothing. A unit the database
refuses puts everything back, as the fishing and the storage fee do. While a pair unit is in flight both characters are held (no second step on either).
**Two processes.** Both characters must be on **the same game process**: the tick that decides has both in memory, and a pair unit cannot be split between two ticks.
If the partner is on another process (or offline) the engagement, the marriage and the divorce together are refused with a clear text before anything is
spent. The divorce **alone** does not need the partner online: it writes the row and the asker's costs only. A second step that arrives for a character
already in a pair unit is refused the same way, so the same two asked twice, or a trade at the same moment, change nothing.

## 2. The ceremony

The pages ([German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat), [French wiki, Le Mariage](https://fr-wiki.metin2.gameforge.com/index.php/Le_Mariage))
say: the pair is taken to the wedding map and married at the Wedding Planner; anybody may come in from any Old Lady; emotions work there without a mask; the
Planner plays the wedding march and can bring snow and a dark sky; the wedding lasts until one of the two declares it ended; who leaves without talking to the
Planner is not married; the preparations cost 1,000,000 yang. What we add is for safety, and each says **our choice**.

- **Place.** A copy of the wedding map for each wedding, made with the machinery of the dungeons' copies ([instances.md](../dungeons/instances.md)): nothing of it is saved,
  and a player inside is saved where he came from. `Game:Marriage:WeddingMap` names the map (empty: weddings are closed and engaging still works), with the
  two entry points, the Planner's point and `PlannerNpc`.
- **Start.** After the engagement, or later at the Old Lady (**Go to the wedding**) with both beside her: the row gets `CeremonyUntil` and after 5 s the two are
  taken in. The one who leaves or loses the connection may return by the Old Lady while the wedding is open.
- **Marriage.** One of the two types the partner's name at the Planner and the partner, near him, says yes in 30 s (our choice: nobody is married without
  saying so).
- **End.** Either of the two says so at the Planner; 5 s later everybody goes where he came from.
- **Time limit** (our choice, safety): `CeremonySeconds` (3600). The copies are few (`MaxWeddings`, 5), so no wedding holds one for ever. At the limit
  everybody goes out; a pair that did not marry loses the engagement, and **what was paid comes back** (our choice, `RefundOnLostCeremony`, default on):
  the yang to the one who asked and an Engagement Ring to each in place of his Wedding Ring.
- **The refund is paid once.** The unit that deletes the row writes what is owed to each (`MarriageRefunds`); each owed row is deleted in the unit that pays
  it. So a restart, a crash between the two or both being offline lose nothing: the owed rows are paid at the next login or at the Old Lady, one with a full
  bag too. The ring part waits while the character has a new pair or no Wedding Ring in the bag.
- **An empty hall** (our choice): with nobody in it nor on the way for `EmptyHallSeconds` (120) it closes. The pair stays engaged, nothing is refunded, and it
  waits `EmptyHallPauseSeconds` (300) before it opens another, so a few accounts cannot hold every hall. The pause is held by one process (a restart or
  another process does not know it). If neither of the two is in the game when the hall empties and the process restarts before one of them is seen, the
  time is still on the row: the pair is annulled with a refund once it is over, instead of staying engaged.
- **Restart.** The copies are gone. Another process may hold the hall of a row, so a row is annulled only by the **time rule**: once `CeremonyUntil` is over
  (the process that ends a hall early does it at once). Until then the Old Lady says the wedding is still booked.
- **A deleted character** (or account): what is owed to him goes with him; what is owed to the other stays. With a wedding booked or going on, the other is
  owed his ring and the yang he paid, as for a lost ceremony: with `RefundOnLostCeremony` off they are noted and dropped when they would be paid.
- **No harm** (our choice): no player can hurt another in a hall.
- **Death.** A copy has no town: who restarts in town goes where he came from.

**Guests.** While a wedding is open, the Old Lady lists the couples; anybody who is not engaged picks one and is taken in after 5 s: no invitation, price,
level or kingdom is asked. Who is trading, has a shop, storage or crafting window open, is fighting or duelling is refused, as for any journey. A hall takes
`MaxGuests` (50, our choice: the pages name no limit). Below `GuestLevel` (10) a guest only watches: no emotions, no gift (no public source).
At the end everybody goes back where he came from. A guest from `GuestLevel` who was in the hall when the vows were said, and is still there at the end,
gets `GuestGiftCount` (5) of `GuestGift` (27002, the middle red potion) (no public source), once for that wedding and once an account. Asking to have been
there for the vows is our choice, so that nobody collects potions by walking through halls. A guest busy with a warp, a sale or another reward at that moment
gets one line, and the potions if he is free within 60 s (our choice). A full bag gets a line and no potions. One wedding gives at most `MaxGuests` x `GuestGiftCount` potions (250 with the defaults). The list
shows the first 20 weddings (our choice) and leaves out a couple when one of the two is hidden from who asks.

**Music, night, snow.** At the Planner either of the two, before or after the vows, switches the wedding march, the night and the snow of their hall on and
off, for free. The German and French wikis name the three at the Planner; no public source says whether one of the two is enough, when, or what it costs.
Everybody in the hall sees them, also who comes in later; whoever leaves gets the normal ones back. The march is offered when `WeddingMusic` names the
client's file (no public source for its name, so it is empty by default).

## 3. Love points, the lovers' items, the ring

### Love points (shown 50 to 100)

`points = min(100, 50 + min(Cap, days * DayRate) + min(Cap, floor(FightUnits / 1,000,000)))`

What the public pages say: the points start at 50 % and end at 100 % ([French wiki, Le Mariage](https://fr-wiki.metin2.gameforge.com/index.php/Le_Mariage)); they rise
with time and faster when the two fight monsters together ([German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat)); with the Feather of Lovers they rise
twice as fast ([English wiki, Item-Shop](https://en-wiki.metin2.gameforge.com/index.php/Item-Shop)). **Every other number here is our choice, no public source**: the
rates, the caps, and that nothing but the feather's end lowers the number. Each is an option (`Game:Marriage`, names below).

| | Without the Feather of Lovers | With it |
|---|---|---|
| `DayRate` (points a day, `LovePointsPerDay`) | 1 | 2 |
| `Cap`, for the days and for the fighting each (`LoveCap`, `LoveFeatherCap`) | 30 | 40 |
| fighting gain | x1 | x2 |

- **Days.** Whole days from `EngagedAt` to now by **the server's clock** (`TimeProvider`, UTC), never the client's. A clock that went back gives 0 days, never negative.
- **Fighting together.** Each time one of the two gains monster experience while the partner is **on the same map**, with or without a party, the pair gains
  `1,000,000 * experience / (LoveExperienceFactor * level^2)` units (the experience after every bonus, the level of the one who gained; `LoveExperienceFactor` 1500,
  our number). 1,000,000 units are one point: at level 50, 3,750,000 experience. The public pages say
  the points rise faster when the two fight monsters together ("gemeinsam", [German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat); "en compagnie
  de votre époux(se)", [French wiki, Le Mariage](https://fr-wiki.metin2.gameforge.com/index.php/Le_Mariage)) and name no distance, so the same map is the rule.
- **Stricter rules, off by default** (our choice, no public source). `LoveSideBySide` also asks for the two to be within the distance at which a party shares
  experience (it applies to the partner's items too); `LovePartnerActiveSeconds` (0: off) also asks for the partner to have dealt or taken a monster's hit in
  these last seconds.
- **Daily limit, off by default.** `LoveFightPointsPerDay` (0: none) caps what fighting adds on one day of the server's clock (UTC). No public page names a limit, and
  the cap of the fighting part (30, or 40 with the feather) already bounds what a long day gives, so 100 still needs days unless the feather is worn. The day and what was gained on it are saved with the row
  (`FightDay`, `FightDayUnits`), so a relog or a restart does not start the day again, and a clock that went back does not either.
- **Read after the queue.** A pair is read from the database only after what this process still has queued is committed; a warp to another process commits it
  before the client is sent on.
- **The sum cannot overflow.** It is worked out in 128 bits and cut to `[0, 40,000,000]` (the largest cap) on **every** add, so whatever the experience the
  stored value is valid at any moment, even if a write is lost.
- **The feather** (one of the two wearing it is enough) counts only while **both are in the game on this process**. Nothing is stored for it: the number
  is worked out from what is true now. When it ends the days count at 1 again and the caps go back to 30, so the number **may fall**; nothing else
  lowers it (not a death, not an absence). 100 needs the days **and** the fighting: at least 20 days without the feather, at least 5 with it.
- **Steps for the items:** 50 to 64, 65 to 79, 80 to 99, 100.
- **One place.** `MarriageRules.LovePoints` and `MarriageRules.Fight`, pure functions with table tests on every edge. A kill adds to the units in the tick and sets
  both partners' copies; the row is saved by the write-behind queue (`SavePairPoints`, the last value of a batch wins, the row named by its id).
- **Seen.** The village guardian says the number. The client's readout is part of M9.

### The lovers' items

Six special items worn in the special places ([special-slots.md](../items/special-slots.md), PR 398's `Game:Special:Kinds`), each a new **effect** with a tier table.
They go only on a **married** character (our choice; one who wears one when the marriage ends keeps it on, with no effect), work only **against monsters**, never in PvP.

The public pages ([English wiki, Item-Shop](https://en-wiki.metin2.gameforge.com/index.php/Item-Shop)) say that one worn item serves both, that the effect depends on
the love points, and the most each gives (the column of 100). **The lower steps are our choice, no public source.** The pages also say each item lasts 3 hours and the
feather some days: that is the time of the item in the operator's data (the special places run it down already).

| Item (the operator names the numbers) | Effect | 50 | 65 | 80 | 100 |
|---|---|---|---|---|---|
| Earrings of Harmony | `LoversPierce`: piercing hit chance % | 4 | 5 | 6 | 8 |
| Earrings of Love | `LoversCritical`: critical hit chance % | 4 | 5 | 6 | 8 |
| Love Bracelet | `LoversExperience`: experience % | 10 | 12 | 15 | 20 |
| Harmony Bracelet | `LoversGuard`: damage taken from monsters, % less | 7 | 9 | 11 | 15 |
| Necklace of Love | `LoversAttack`: attack | 20 | 25 | 30 | 40 |
| Necklace of Harmony | `LoversDefence`: defence | 12 | 16 | 20 | 30 |

- **One worn item serves both.** If either wears it, both have it. Two equal items do not add.
- **The wearer** always has it, even with the partner offline. **The partner** has it while he is on the **same map** as the wearer ("auf derselben Map", [German wiki, Heirat](https://de-wiki.metin2.gameforge.com/index.php/Heirat)). An item taken off stops at once.
- The tier numbers are `Game:Marriage:Tiers` with the table as default (names `Pierce`, `Critical`, `Experience`, `Guard`, `Attack`, `Defence`). Which items are
  which is `Game:Special:Kinds`, as is the feather (`LoveFeather`).
- Worked out once a second for each player with a pair, never on a hit: a change of the equipment, the pair or the partner's map counts within a second.
  Read at the hit chances, `ScaleExperience`, the damage from monsters, the attack bonus and the defence. This closes the marriage line of F2-20.

### The Wedding Ring

Used from the bag, takes the user to the partner. It never wears out and has no wait of its own.

- **Cost:** 30 % of the user's maximum MP.
- **Every refusal is asked before anything is spent** (**our choice**: nothing is spent on a refused use).
  Refused when: the partner is offline, on another channel or dead; the user is dead; either is in a duel or an arena; the user is busy (trade, shop,
  storage open, or closed a few seconds ago, or just after an upgrade: the limits of the return scrolls); the partner is in a place where nobody can be
  called, or the user is in one (**the ring cannot be used from there either**). The places are in `Game:Marriage:RingRefusedMaps`: the monkey dungeons,
  the Demon Tower, the second and third spider dungeons, the Grotto of Exile, the guild castle. Any copy refuses by being a copy (so the wedding too).
  Four maps of the highest levels need level 90 (`RingLevelMaps`).
- **How.** The arrival is the party call's (`TryPlaceBeside`): a free cell beside the partner with a free line to it. The MP is taken in the same tick
  step as the move, after every check.

## 4. Data

`Marriages`, one row for a pair:

| Column | Type | Notes |
|---|---|---|
| `Id` | uint, key | |
| `LowPlayerId`, `HighPlayerId` | uint, foreign keys to `Players`, **cascade on delete** | `Low < High`. Each column is **unique**. A character that is Low in one row and High in another is not stopped by the table: the pair unit checks it, holding both characters |
| `State` | byte | 1 engaged, 2 married |
| `EngagedAt` | UTC datetime | the days count from it |
| `MarriedAt` | UTC datetime, null | |
| `CeremonyUntil` | UTC datetime, null | when the open wedding ends; a row with it and no open hall is annulled when one of the two is next seen |
| `AskerId`, `PaidYang` | uint, long | who paid for the engagement and how much, for the refund |
| `FightUnits` | long | clamped to `[0, 40,000,000]` |
| `FightDay`, `FightDayUnits` | int, long | the day of the daily limit and what was gained on it |

Migrations for **three providers** (Sqlite, MySQL, PostgreSQL), `AddMarriages`, `AddMarriageFightDay` and `AddMarriageRefunds` (the last also adds the table `MarriageRefunds`: one row for each thing owed), covered by the migration test that exists. No old table changes.

**What is deleted**
- **A character:** the row goes with it (cascade). The partner finds no row at his next login and nothing else happens: the table keeps no trace of a deleted
  pair, so there is nothing to say "once" from. His Wedding Ring stays inert until the guardian takes it. He pays nothing.
- **An account:** each of its characters, so the same for each. A pair whose two characters are on one account goes in one delete.
- **A rename or a move of the character:** nothing; the row holds ids.
- **Memory:** the `MarriageView` of a player (partner id and name, state, points) is built in the load unit at login and dropped at exit. Presence of the
  partner is the world's (same process). Across processes only the friends' `friends:online:<name>` key tells online or not.
- **Before it is read** (also after a warp) nothing takes the player for unmarried: the Old Lady, the guardian, the Wedding Planner, the Wedding Ring, a
  lovers' item and what a lost ceremony owes him answer "try again in a moment" or wait. A read that fails is tried again after 10, 20, 40 and then 55 s. The lovers' bonus
  starts when the pair is read. Our choice, no public source.

## 5. Packets and the client

A married character is told, once a second and only what changed:

| What | How | When |
|---|---|---|
| partner's name and love points | `LoverInfo` (GC 131, 27 bytes) | login, the wedding, a new partner |
| love points | `LovePointUpdate` (GC 132, 2 bytes) | the shown number changes |
| partner online or not | chat command `lover_login`, `lover_logout` | each change |
| partner near or far | chat command `lover_near`, `lover_far` | each change; **near** is on the same map, as for the items (our choice) |
| the marriage ended | chat command `lover_divorce` | once |

Two more things are shown, married or not:

| What | How | When |
|---|---|---|
| the amulet of the lovers' items (`LoversAmulet`, 71145) | special effect 24 (`SpecialEffect`, GC 114), to the wearer and all in sight | once, when it is put on; not at login. Only if the operator has 71145 among the lovers' items |
| the time in which love grows faster (the feather) | affect 505 (`AffectAdd`, `AffectRemove`), seconds left, no bonus | when a feather goes on and at each entry into the game while it is worn; it goes when the feather does |

A hidden partner reads as far, never near, as the Wedding Ring answers "away" for one. The partner follows the friends list of `docs/design/world/visibility.md`: a hidden player stays in the game; an invisible staff member, when that is built, reads as
not in it. With several processes, a partner on another one reads
as not in the game too.

The client draws the heart and its grade from the points, and puts the partner under "Family" in the friend list itself. The name box and the yes or no
are the NPC dialog. In a wedding hall, command lines of the chat (`ChatOutcoming`, `TPacketGCChat`): `PlayMusic <0|1> <file>`, `DayMode light` or `dark`, `xmas_snow <0|1>`.

## 6. Our choices

- **Any two characters may marry, whatever the sex** (our choice; the public pages describe a man and a woman). `Game:Marriage:RequireOppositeSex` (default **false**)
  turns that rule back on. The outfits follow it: each wears **one of** the outfits in `Game:Marriage:Outfits` (the tuxedo and the wedding dress
  by default, 2,000,000 and 2,500,000 yang in the shop, not a cost of the marriage), whatever the sex, as far as the item's own sex limit lets him wear it.
- **Same kingdom, level 25 or more, at most 15 apart, one ring each** are the rules of the public pages, unchanged. They are options with those numbers
  (`RequireSameKingdom`, `MinLevel`, `MaxLevelGap`) so the owner can change them.
- **A lost ceremony gives the rings and the yang back** (our choice: a lost connection must not cost both their rings and yang). `RefundOnLostCeremony` (default **on**) can be turned off to keep the public pages' rule that nothing is returned.
- The partner's items work on the **same map**, not just the same process, as the public pages say.
- The ring quest ("Revenge for the Ringtrader": level 25, 30 own kills, once) is content for the `quest-designer`. Until it exists the operator sells or
  gives the ring. Rings, outfits, feather, the six items and the guest gift are **operator data** (`Game:Marriage:Items`), never fixed in code.

## 7. Parts, in the order to build them

Each is one PR. Each that touches the game has a headless E2E scenario.

| Part | What | Needs | Tests |
|---|---|---|---|
| **M1** Rules and data | `Marriages` and its migration (three providers), `MarriageRules` (love points, tiers, every condition as a pure function), the options with section 6's defaults | nothing | tables on every edge of the points; the clamp; the migration tests |
| **M2** The view | `MarriageView` at login and exit, the partner's presence, the kingdom-change refusal, the cascade for a character and an account, the "partner gone" line | M1 | E2E: a row made by the test; a deleted character; the kingdom refusal |
| **M3** Engagement | the Old Lady, the typed name, the 30 s question, the pair unit and its costs, rings and outfits, the conditions read again at the end | M1, M2 | E2E: two bots engage; each condition fails once with nothing spent; a full bag; a refused unit puts everything back |
| **M4** Divorce | the guardian: together and alone, the 24 h rule, the leftover ring | M3 | E2E: both ways; before 24 h; the costs |
| **M5** Love points | the kill hook, the feather as a special-item effect, the day by the server's clock, the readout (server side) | M2 | tables; E2E: two bots kill on one map and on two; the number falls and rises with the feather |
| **M6** The lovers' items | the six effects, the tiers, one item serving both, monsters only | M5 | E2E: damage and experience with the item, with the partner on another map, in PvP |
| **M7** The Wedding Ring | the teleport and every refusal asked before the cost | M2 | E2E: each refusal leaves the MP; success; the refused places both ways |
| **M8** The ceremony | the copy of the wedding map, the Planner, guests, the end, the potions, the restart cleanup | M3 and the map data | E2E: engage, go, marry; leaving, dying and a lost connection; the hour ending; a guest |
| **M9** The client | the packets, their byte tests and the windows | M2, M5 | `ClientPacketTests`; a headless scenario that reads them |

M1 to M4 and M7 need no map and no client. M5 and M6 are right without the client; M9 only makes them visible.

## 8. To confirm

- The packets of section 5 (M9).
- Whether the Wedding Ring's "same channel" needs more than the same process once there are several channels. Today there is one.
- A refund that cannot be paid at once (a full bag, no Wedding Ring to swap back) keeps its owed row: it is paid at the next login or at the Old Lady.

## 9. The ceremony (M8): the plan

Section 2 has the rules. Built: the options, the copy of the wedding map, the start, the Planner, the end with the refund and the restart
(`E2E/Marriages/MarriageWeddingTests`). To build:

7. **Guests** (built): the Old Lady's list of weddings, watchers below level 10, emotions without a mask.
8. **Music, night, snow** (built).
