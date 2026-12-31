# Trades between players

Packets: CG 0x1B (`ExchangeRequest`) and GC 0x2A (`ExchangeReply`). Code: `PlayerUtils/Trade.cs`.

## Rules

- A click on another player opens the window on both sides at the same time. There is no request or answer, as in the original.
- The window has 12 cells (4x3). An item takes its real height (1 to 3 cells).
- Each side adds and removes items, sets the yang offered (each value replaces the previous one; 0 is ignored), accepts or cancels.
- Each player opens at most one trade per second.
- It only opens at a distance under 1000, on the same map, with both alive and with no shop, quest window, sash window or other trade.
- It does not open within `Game:Portals:FightSeconds` of a hit given or taken, by either of the two. The one who asks is told; when it is the other who fought, he reads that the other cannot trade now.
- A hit given or taken after the window has opened does not close it.
- Only items from the bag go, without the `GIVE` flag and outside any other window. An item in the window does not move, get used, dropped, destroyed, sold or equipped (`IsHeld`). An item with a write in progress (being used, dropped, sold or placed) does not go either; if one starts after the offer, the final step cancels the trade.
- The yang offered does not go over what the player has. A player who would end up with 2,000,000,000 or more, and with more than they had, is refused; one who only gives, or is already at the limit and receives nothing, is not.
- A death closes it before the items lost at a death are drawn (`docs/design/combat/pvp-modes.md`), so what was offered is drawn as the rest of the bag.
- It cancels by itself on distance, death, map change, leaving the game, closing the connection, choosing a character and server shutdown.
- The client is not trusted: positions, cells, amounts, unknown subheaders and out-of-order packets are ignored without closing the connection.

## Same as the original

Window and cells, distance, no request step, yang that replaces the value, `Accept` reset to zero when something changes, full cancel if the final step fails, `GIVE` flag.

## Better than the original

- A change after an accept voids both accepts and warns the other player (the original blocked the change).
- The final step checks everything again against the real state of the bags (owner, cell, amount, sockets, bonuses, yang), not against what the window showed.
- The space counts the items that leave the bag, so two full bags can trade.
- The write is one single unit with both characters (one row per character, also for the one that only gives or only receives). If the database refuses it, neither side keeps the trade and both sessions end; on the next login each reads what the database has.
- Before an accept is counted, both sessions must be the current ones and the write queue must be accepting.
- What arrives through a trade is not dropped, sold, used or given, and the yang received is not thrown on the ground, until the database decides the unit; so a refused unit never leaves the same thing twice.
- The log has one line per item traded (id, vnum, amount, from whom to whom) and one summary line.
- The bag position is not revealed to the other player when an item is removed.

## Messages

- `Este item não pode ser trocado.` / `Este item está em uso e não pode ser trocado agora.`
- `O item não cabe nesse lugar da janela de troca.`
- `Não podes trocar agora.` / `{nome} não pode trocar agora.` / `Estás demasiado longe para trocar.`
- `{nome} já está a trocar com outra pessoa.` / `Não tens esse yang.`
- `Espera um segundo antes de abrir outra troca.`
- `A troca ainda está a ser guardada. Tenta outra vez daqui a pouco.` (when dropping yang)
- `{nome} ficaria com demasiado yang.`
- `{nome} alterou a troca. As aceitações foram anuladas.`
- `{nome} cancelou a troca.`
- `A troca foi cancelada: estão demasiado afastados.` / `{nome} morreu.` / `{nome} saiu.`
- `A troca foi cancelada: {nome} não tem espaço no inventário.`
- `A troca foi cancelada: um item de {nome} mudou.` / `{nome} já não tem o yang oferecido.`
- `Troca concluída com {nome}.`

Out of scope: won (F2-12).

## After the first version (S2-42)

- Setting the yang to 0 takes the offer back and tells the other player (it was ignored).
- An item that leaves the bag in a trade takes its quick bar shortcut with it (`PlayerEntity.ClearShortcutsOf`, called where the clients are told).
- With no room in a bag the window stays open: nothing moves, the acceptances are taken back and both players are told who has no room, so they can take something out and accept again (it was closed).
- `/refuse_trade` toggles refusing to be asked for a trade, for the session. The options window of F2-25 will keep it with the character.

## Sorting the bag (S2-67)

`/sort_bag` (every player; the button of the client's bag) sorts the **bag only**, not what is worn, not the storage.

- **Order:** equipment (weapons, armour, costumes, rods, picks), potions (`USE`), materials (`METIN`), skill books, the rest; then by item number, then the fuller stack first. Sorting a sorted bag changes nothing and sends nothing.
- **Joins:** stacks of the same plain item (no sockets, no bonuses) join up to 200, the first by cell filled first. A group that holds a stack above 200 is left alone.
- **Room:** the plan (`PlayerUtils/BagSort.cs`, pure) places every item in the first free cell, page by page. Items of two and three cells can leave holes that the order cannot fill; then the items of more than one cell stay where they are and the single-cell items are ordered around them, which always fits. Tried with 5,000 random bags (full ones too): nothing created or lost, nothing overlaps, never a failure for lack of room.
- **One unit:** every changed row is saved in one write unit, all or nothing, with memory changed as the other moves do. A refused write puts every cell and count back and throws; an unknown outcome ends the session (the one rule of `WriteWasNotDone`).
- **Not while anything is in flight:** the sort is refused while the bag has any mark at all (`Inventory.AnyBusy`), not only on the items it lists: the flows that take an item out of its cell before their write ends, or reserve a cell for one coming in, mark it before their first await. They are: putting a piece on and swapping, taking a piece off, moving an item in the bag, placing a new item (pickup, purchase, reward, trade, unequip), a use, a join, a split, a sale, a quest taking an item, an upgrade and the sash and storage windows. Drop, destroy and move refuse a held item (`CanUnequip` asks `IsHeld`). `Inventory.RemoveItem` clears a cell only if it holds that very item, and the sort checks the same before it detaches.
- **While it is written** the tick goes on, so every item of the bag is held (nothing is dropped, sold, used, moved or given) and the bag is sealed (`Inventory.Sealed`: every place that puts an item in, a join included, answers as a full bag: pickup, purchase, reward, trade, unequip). The undo then changes only the items the sort changed, in place, and checks that they fit (otherwise the session ends). A warp or a death touches no item; a logout saves what memory has, the same rows the unit writes.
- **Refused** while a trade, shop, private shop, dialog, sash or storage window is open, or any item is held (in a trade, an upgrade, a sale). At most one sort in 5 seconds per player.
- **Log:** a change of cell writes no line; only the joins do, all under one operation with `MoveReason.BagSorted`, which is left out of the economy totals (`IsMoveOnly`).
- **Client:** one `SetItem` per cell that changed (a full bag: at most 180, none for items that stay), plus an empty one for a cell that is free now; the shortcuts that pointed at a moved item follow it (at most 8 packets, memory only until logout).
