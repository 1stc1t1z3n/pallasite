# The question "why not now" (AR-01)

`PlayerEntity.WhyNot(Activity)` answers one question for the market, the trade and the private shops, the storage, the sorting of the bag, the founding of a guild and the
visits to a shop: may this player do it now, and if not, why? Null is yes. The answer is a `Refusal` (a `Reason` and an argument), not a text: a portal NPC has nobody
to read one, and a test wants the reason. `Refusal.Text` is the default text of the reason (PT and EN, `Texts.Refusal`); a module with a wording of its own keeps it.

The first reason in this order wins, so the same state gives the same answer everywhere:
`Dead` (it has a text), `Gone` (not on a map, leaving, warping, the session ends: silent), `MarketBusy`, `Trade`, `Shop` (an NPC's, his own, or one he visits), `Storage`, `Sash`, `Dialog`, `Pending`
(a write of a trade in flight, or the reward of a quest being given).

The only difference between activities is that opening the storage comes from the NPC's dialog and is the storage itself, so `Storage` skips `Dialog` and `Storage`.

Opening a trade (of both players) and a private shop also ask for the `Game:Portals:FightSeconds` after a hit given or taken (`Fight`), as the arena and the NPCs that take a player to another place do.

## What the old lists allowed that this one refuses

`WhyNotTests` writes out each old list and checks that the new one never allows what an old one refused, and that the states where it refuses more are exactly these
(a flag alone, the others off). The lists differ for no reason that I could find, so the new one has all of them for all; the first column is what the old one ignored.

| Activity (old list) | Ignored by the old list |
|---|---|
| Trade and own shop (`CanStartTrade`) | a market request in flight, a trade in progress, a write of a trade, a reward being given |
| Storage (`StorageWindow.CanStart`) | a market request in flight |
| Market (`MarketService.Gate`) | a dialog open, a reward being given |
| Sort (`CanSortBag`) | a market request in flight, a reward being given |
| Found a guild (`GuildFounding`) | a market request, a shop visited, a dialog, a write of a trade, a reward |
| Visit a shop (`ClickNpcHandler`) | a market request, a trade, an NPC's shop, a write of a trade, a reward |

I would keep the new one in every row: each state in the table is a window or a write in flight, and the activities in the column move items or yang. The storage
window and the sash window are not in the table (they cannot be opened in the test world); they are the same in the old and the new lists.

## What is said

An action that does nothing says why, with a text of its own or of `Texts.Refusal`. `PlayerEntity.SayWhy` sends it, each text at most once a second, so a key held down does not
fill the chat. The text is about his own state and his own items only; nothing is said about a player he does not see.

| Action | Said |
|---|---|
| A piece dragged onto the body, or used | what he lacks: class, sex, level, stats, or the weapon costume that is on; the place is taken |
| An item moved in the bag to a cell with no room; put in, taken from or moved in the storage | the item does not fit there |
| The weapon under a weapon costume moved, dropped or destroyed | the costume comes off first |
| An item used whose time ended, or that a window or a write has; the worn piece it would replace likewise | its time ended, or it is in use |
| A box opened while a reward or a write waits | the earlier request is not done |
| A player's shop clicked while busy | the reason of `WhyNot(Visit)` |
| The storage closed after the password | too far, or the reason of `WhyNot(Storage)` |
| An NPC's shop, or the sash window: opened, or used, too far away or with another window open | too far, or the window |
| A key of a dungeon picked up while the bag is being written, or moved in the bag | the earlier request is not done; the key stays in its place |

28 Dec 2026, the coordinator's decision: these actions tell why, on by default; no rule or number changes, only a line is said; no public source, our choice.

Whether the classic client already shows a line of its own for a piece that cannot be worn, or for a cell that is taken, is not checked with a real client: the public pages
looked at do not say. If it does, ours goes for that action, so that nobody reads it twice.

Silent on purpose: an item let go where it was, and a place of the body that is for another kind of item.

## Next

Each module moves to it in its own PR: the portals (`WhyNotTravel`, which keeps the level, the kingdom and the fight timer and adds the duel and the war), the dungeons
(`DungeonManager`, the `Busy` line), the market (`Gate`, `WhyNot`, the copy of the list in the box), then the rest of main. The market's `YangBusy` (ME3) is a reason of
its own and goes after `MarketBusy` when ME3 is in main. The arenas add `InMatch` and `Queued`.

The market has moved: `MarketService.WhyNot` asks `WhyNot(Activity.Market)` and adds the duel and the fight (its own); after the hold, its own request is in flight, so it asks with
`ownMarketRequest` (the busy flag alone is not a reason). The search keeps its shorter question (`WhyNotLooking`: leaving and the duel), because looking is allowed in more places than acting.

Not moved on purpose: the push's guard (`Entity.Push`: trade, own shop, visiting) and the yang-only refusals of the NPC shop, the refine, the sash combine, the dropped yang, the rewards and the boxes ask a narrower question than `WhyNot` (the first reason of a list, and windows that are open on purpose); do not move them.
A visit to a private shop is not refused by another visit: the new one ends the first, as it always did.
