using System.Collections.ObjectModel;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Core.Utils;
using Pallasite.Game.Persistence;
using Serilog;

namespace Pallasite.Game.PlayerUtils;

public static class InventoryConstants
{
    public const ushort DEFAULT_INVENTORY_WIDTH = 5;
    public const ushort DEFAULT_INVENTORY_HEIGHT = 9;
    public const ushort DEFAULT_INVENTORY_PAGES = 4;
}

public class Inventory : IInventory
{
    private class Page
    {
        private readonly IItemManager _itemManager;
        private readonly Inventory _bag;
        private ushort _width;
        private ushort _height;

        private readonly Grid<ItemInstance?> _grid;

        public Page(Inventory bag, IItemManager itemManager, ushort width, ushort height)
        {
            _bag = bag;
            _itemManager = itemManager;
            _width = width;
            _height = height;

            _grid = new Grid<ItemInstance?>(_width, _height);
        }

        public ItemInstance? GetItem(long position)
        {
            if (position < 0) return null;
            if (position >= _width * _height) return null;

            var x = (uint)(position % _width);
            var y = (uint)(position / _width);

            return _grid.Get(x, y);
        }

        public bool RemoveItem(long position)
        {
            if (position < 0) return false;
            if (position >= _width * _height) return false;

            var x = (uint)(position % _width);
            var y = (uint)(position / _width);

            var item = _grid.Get(x, y);
            if (item is null) return false;

            var proto = _itemManager.GetItem(item.ItemId);
            if (proto is null) return false;

            var itemSize = Math.Max(proto.Size, (byte)1);
            for (byte i = 0; i < itemSize; i++)
            {
                _grid.Set(x, y + i, null);
            }

            _bag.Written?.Invoke();
            return true;
        }

        /// <summary>
        /// Tries to place the given item in the inventory page
        /// </summary>
        /// <param name="item">Item to place</param>
        /// <returns>Position it got asserted or -1 if no space was found</returns>
        public long Place(ItemInstance item)
        {
            for (uint y = 0; y < _height; y++)
            {
                for (uint x = 0; x < _width; x++)
                {
                    if (Place(item, x, y)) return x + y * _width;
                }
            }

            return -1;
        }

        public bool Place(ItemInstance item, uint x, uint y)
        {
            var proto = _itemManager.GetItem(item.ItemId);
            if (proto is null) return false;
            var itemSize = Math.Max(proto.Size, (byte)1);

            // Check if all required positions are free and in bounds
            if (!IsSpaceAvailable(x, y, itemSize)) return false;

            // Place the item
            for (byte i = 0; i < itemSize; i++)
            {
                _grid.Set(x, y + i, item);
            }

            _bag.Written?.Invoke();
            return true;
        }

        public bool Place(ItemInstance item, long position)
        {
            if (position < 0) return false;
            if (position >= _width * _height) return false;

            var x = (uint)(position % _width);
            var y = (uint)(position / _width);

            return Place(item, x, y);
        }

        public bool IsSpaceAvailable(ItemInstance item, long position)
        {
            if (position < 0) return false;
            if (position >= _width * _height) return false;

            var x = (uint)(position % _width);
            var y = (uint)(position / _width);

            var proto = _itemManager.GetItem(item.ItemId);
            if (proto is null) return false;

            return IsSpaceAvailable(x, y, Math.Max(proto.Size, (byte)1));
        }

        /// <summary>Some free place of the item's real size, without taking it</summary>
        public bool HasSpaceFor(ItemInstance item)
        {
            var size = (byte)Math.Max((int)(_itemManager.GetItem(item.ItemId)?.Size ?? 1), 1);
            for (uint y = 0; y < _height; y++)
            {
                for (uint x = 0; x < _width; x++)
                {
                    if (IsSpaceAvailable(x, y, size)) return true;
                }
            }

            return false;
        }

        public bool IsSpaceAvailable(uint x, uint y, byte size)
        {
            if (size == 0) size = 1;
            for (byte i = 0; i < size; i++)
            {
                if (y + i >= _height) return false;

                if (_grid.Get(x, y + i) is not null)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public event EventHandler<SlotChangedEventArgs>? OnSlotChanged;
    public uint Owner { get; private set; }
    public WindowType Window { get; private set; }

    public ReadOnlyCollection<ItemInstance> Items
    {
        get
        {
            Holder?.AssertReadOnTick("Inventory.Items read outside the tick"); // Debug only: a walk while the tick changes the list tears
            return _items.AsReadOnly();
        }
    }

    /// <summary>The player this bag is of, for the Debug check of <see cref="Items"/></summary>
    internal World.Entities.PlayerEntity? Holder { get; set; }

    public IEquipment EquipmentWindow { get; private set; }

    /// <summary>The bag's items without the wrapper <see cref="Items"/> makes (read in the tick)</summary>
    internal IReadOnlyList<ItemInstance> ItemList => _items;


    public long Size
    {
        get { return _width * _height * _pages.Length; }
    }

    private readonly Page[] _pages;
    private readonly IItemManager _itemManager;
    private ushort _width;
    private ushort _height;
    private readonly List<ItemInstance> _items = new List<ItemInstance>();
    private readonly ICacheManager _cacheManager;
    private readonly IItemRepository _itemRepository;

    public Inventory(IItemManager itemManager, ICacheManager cacheManager,
        IItemRepository itemRepository, uint owner, WindowType window, ushort width, ushort height, ushort pages, int beltStart = 0)
    {
        Owner = owner;
        Window = window;

        _itemManager = itemManager;
        _cacheManager = cacheManager;
        _itemRepository = itemRepository;
        _width = width;
        _height = height;

        // Initialize pages
        _pages = new Page[pages];
        for (var i = 0; i < pages; i++)
        {
            _pages[i] = new Page(this, _itemManager, width, height);
        }

        // Initialize equipment
        EquipmentWindow = new Equipment(Owner, Size) { Written = () => Written?.Invoke(), BeltStart = beltStart };
    }

    public async Task LoadAsync()
    {
        _items.Clear();

        var pageSize = _width * _height;
        // one query for the database rows, never item:{id}: an entry left behind by a crash would win over them
        foreach (var item in await _itemRepository.GetItemsForPlayerAsync(Owner, Window))
        {
            // Calculate page
            var page = item.Position / pageSize;
            if (page >= _pages.Length)
            {
                if (!EquipmentWindow.SetItem(item))
                {
                    Log.Warning("Failed to load item {Id} in position {Position} as it is outside the inventory!",
                        item.Id, item.Position);
                }

                continue;
            }

            if (!_pages[page].Place(item, item.Position - page * pageSize))
            {
                Log.Warning($"Failed to place item in inventory");
            }
            else
            {
                _items.Add(item);
            }
        }
    }

    /// <summary>
    /// Places an item in the inventory in the first possible slot. Equipment items will be placed in the inventory
    /// too and not be equipped by default. If no space is available items may be equipped.
    /// </summary>
    /// <param name="item"></param>
    /// <returns>True if placement was successful. False if no space is available</returns>
    public async Task<bool> PlaceItemAsync(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Mark(item); // before the first await: nothing else moves, uses or takes it until the write is decided
        try
        {
            return await PlaceMarkedAsync(item);
        }
        finally
        {
            Unmark(item);
        }
    }

    private async Task<bool> PlaceMarkedAsync(ItemInstance item)
    {
        if (Sealed) return false;
        for (var i = 0; i < _pages.Length; i++)
        {
            var page = _pages[i];

            var position = page.Place(item);
            if (position != -1)
            {
                var slot = (uint)(position + i * _width * _height);
                var refused = false;
                try
                {
                    await item.SetAsync(_cacheManager, Owner, Window, slot, _itemRepository);
                }
                catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
                {
                    refused = true;
                    throw;
                }
                finally
                {
                    // SetAsync puts the item back when the database write fails: then free the slot again.
                    // If only a cache step after the write threw, the item is stored, so it stays. A refusal
                    // decides alone: put back, the item can look stored here (dropped from this very slot).
                    if (!refused && IsStoredAt(item, slot))
                        _items.Add(item);
                    else if (ReferenceEquals(page.GetItem(position), item))
                        page.RemoveItem(position); // only the reservation of this item
                }


                var wearSlot = _itemManager.GetWearSlot(item.ItemId);
                if (wearSlot is not null && position == EquipmentWindow.GetWearPosition(_itemManager, item.ItemId))
                {
                    // if item is now "equipped"
                    OnSlotChanged?.Invoke(this, new SlotChangedEventArgs(item, wearSlot.Value));
                }

                return true;
            }
        }

        // No space left in inventory
        return false;
    }

    /// <summary>
    /// Places an item in the inventory at the given position. The position must be inside a valid inventory window.
    /// Equipment window is not valid.
    /// </summary>
    /// <param name="item">Instance to place in inventory</param>
    /// <param name="position">Where to place it</param>
    /// <returns>True if placement was successful. May be false if the slot is occupied</returns>
    public async Task<bool> PlaceItemAsync(ItemInstance item, ushort position)
    {
        ArgumentNullException.ThrowIfNull(item);
        Mark(item);
        try
        {
            return await PlaceMarkedAsync(item, position);
        }
        finally
        {
            Unmark(item);
        }
    }

    private async Task<bool> PlaceMarkedAsync(ItemInstance item, ushort position)
    {
        if (Sealed) return false;
        if (IsBeltCell(position)) return await PlaceInBeltAsync(item, position);
        var pageSize = _width * _height;
        var page = position / pageSize;
        if (page >= _pages.Length)
        {
            return false;
        }

        if (_pages[page].Place(item, position - page * pageSize))
        {
            var refused = false;
            try
            {
                await item.SetAsync(_cacheManager, Owner, Window, position, _itemRepository);
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                refused = true;
                throw;
            }
            finally
            {
                // like above: the slot follows the database write
                if (!refused && IsStoredAt(item, position))
                    _items.Add(item);
                else if (ReferenceEquals(_pages[page].GetItem(position - page * pageSize), item))
                    _pages[page].RemoveItem(position - page * pageSize);
            }

            return true;
        }

        return false;
    }

    /// <summary>The owner's rule for a cell of the belt: the worn belt has it open and the item is of a kind that goes in</summary>
    internal Func<ItemInstance, ushort, bool>? BeltAccepts { get; set; }

    /// <summary>The position is a cell of the belt's own bag: no free place search reaches it, and <see cref="Items"/> has nothing of it</summary>
    internal bool IsBeltCell(long position) => ((Equipment)EquipmentWindow).BeltCell(position) >= 0;

    private async Task<bool> PlaceInBeltAsync(ItemInstance item, ushort position)
    {
        // the cell is open, empty and takes this kind of item: asked here, whatever the caller did. Nobody to ask: nothing goes in
        if (EquipmentWindow.GetItem(position) is not null || BeltAccepts?.Invoke(item, position) != true) return false;
        EquipmentWindow.SetItem(item, position);
        var stored = false;
        try
        {
            await item.SetAsync(_cacheManager, Owner, Window, position, _itemRepository);
            stored = true;
        }
        catch (Exception e) when (e is not (DeadLetterException or WriteBehindStoppedException))
        {
            stored = IsStoredAt(item, position); // as for a cell of the bag: the cell follows the database write
            throw;
        }
        finally
        {
            // by the cell, not by the item's position: a refused write put the old one back
            if (!stored && ReferenceEquals(EquipmentWindow.GetItem(position), item))
            {
                item.Position = position;
                EquipmentWindow.RemoveItem(item);
            }
        }

        return true;
    }

    /// <summary>
    /// Puts an item back at its own position, in memory only: the database already has it there. If another item
    /// took that slot meanwhile (a GM give while the refused write waited, S1-80), the first free slot, also in
    /// memory only: this comes after a dead letter or a stopped queue, so the session writes nothing more and the
    /// next login loads the database's slot. False only with no free slot at all.
    /// </summary>
    internal bool PutBack(ItemInstance item)
    {
        if (IsBeltCell(item.Position) && EquipmentWindow.GetItem((ushort)item.Position) is null) return EquipmentWindow.SetItem(item, (ushort)item.Position);
        var pageSize = _width * _height;
        var page = item.Position / pageSize;
        if (page < _pages.Length && _pages[page].Place(item, item.Position - page * pageSize))
        {
            _items.Add(item);
            return true;
        }

        return TryPlaceFirstFree(item);
    }

    /// <summary>
    /// Puts an item in the first free slot, in memory only: no I/O, so it can run in the tick between a check and a
    /// change (a trade). The item takes this inventory's owner, window and the slot; the caller writes the row.
    /// False, and nothing changed, when no slot of its real size is free.
    /// </summary>
    internal bool TryPlaceFirstFree(ItemInstance item)
    {
        if (Sealed) return false;
        var pageSize = _width * _height;
        for (var i = 0; i < _pages.Length; i++)
        {
            var position = _pages[i].Place(item);
            if (position == -1) continue;

            (item.PlayerId, item.Window, item.Position) = (Owner, Window, (uint)(position + i * pageSize));
            _items.Add(item);
            return true;
        }

        return false;
    }

    /// <summary>The place of an item in the order of the sort: equipment, potions (what is used), materials (stones), books, the rest</summary>
    internal int SortKindOf(ItemInstance item) => (EItemType?)(_itemManager.GetItem(item.ItemId)?.Type) switch
    {
        EItemType.WEAPON or EItemType.ARMOR or EItemType.COSTUME or EItemType.ROD or EItemType.PICK => BagSort.KindEquipment,
        EItemType.USE => BagSort.KindPotions,
        EItemType.METIN => BagSort.KindMaterials,
        EItemType.SKILLBOOK => BagSort.KindBooks,
        _ => BagSort.KindRest,
    };

    /// <summary>The most one stack holds, as in the original</summary>
    internal const byte MaxStack = 200;

    /// <summary>
    /// The bag takes no new item (a sort is being written): every way an item is placed here answers as a full bag, so
    /// a pickup, a purchase, a reward, a trade or an unequip waits for another time. Only the tick changes it.
    /// </summary>
    internal bool Sealed
    {
        get => _sealed;
        set
        {
            _sealed = value;
            Written?.Invoke();
        }
    }

    private bool _sealed;

    /// <summary>
    /// Told at every write of a cell, of the bag or worn, and when a seal or a busy item ends: what follows the bag is
    /// looked at again only then, so a quiet tick does not reach for it
    /// </summary>
    internal Action? Written { get; set; }

    /// <summary>In memory only: the items leave their cells and the list (the first half of moving them, see <see cref="Attach"/>)</summary>
    internal bool Detach(IEnumerable<ItemInstance> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var all = true;
        foreach (var item in items)
        {
            all &= IsInCell(item);
            RemoveItem(item);
        }

        return all;
    }

    /// <summary>The item is the one in the cell its <see cref="ItemInstance.Position"/> says (and so a removal by position takes it out)</summary>
    internal bool IsInCell(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBeltCell(item.Position)) return ReferenceEquals(EquipmentWindow.GetItem((ushort)item.Position), item);
        var pageSize = _width * _height;
        var page = item.Position / pageSize;
        return page < _pages.Length && ReferenceEquals(_pages[page].GetItem(item.Position - page * pageSize), item);
    }

    /// <summary>
    /// Some item has a write in flight (<see cref="Mark"/>). Flows that take an item out of its cell, or reserve a cell for one
    /// that is coming in, mark it before their first await, so while this is true the cells and the list do not say all that is going on
    /// </summary>
    internal bool AnyBusy => _busy.Count > 0;

    /// <summary>
    /// In memory only: the items take the cell their <see cref="ItemInstance.Position"/> says and join the list. False when one does
    /// not fit (then the ones before it stay placed: the caller takes them out with <see cref="Detach"/> or ends the session).
    /// </summary>
    internal bool Attach(IEnumerable<ItemInstance> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var pageSize = _width * _height;
        foreach (var item in items)
        {
            var page = (int)(item.Position / pageSize);
            if (page >= _pages.Length || !_pages[page].Place(item, item.Position - page * pageSize)) return false;
            _items.Add(item);
        }

        return true;
    }

    /// <summary>The sort's view of the bag: the page layout and the most one stack holds</summary>
    internal (int Width, int Height, int Pages) Layout => (_width, _height, _pages.Length);

    /// <summary>The size in cells of an item (1 to 3; 1 when its proto is unknown)</summary>
    internal int CellsOf(ItemInstance item) => Math.Max((int)(_itemManager.GetItem(item.ItemId)?.Size ?? 1), 1);

    /// <summary>The proto flag of an item that stacks</summary>
    internal const uint StackableFlag = 1 << 2;

    /// <summary>The most of an item one place holds: a stack for what stacks, one for the rest. What a prize or a reward may give of it is never more</summary>
    internal static int MostInOnePlace(uint protoFlags) => (protoFlags & StackableFlag) != 0 ? MaxStack : 1;

    /// <summary>
    /// Stackable by the proto and with nothing of its own: a socket or a bonus (also a timed item's clock, which sits in
    /// a socket) makes it a single item that never joins another. The one exception is a <see cref="EItemType.BLEND"/>
    /// (the energy crystal): its fields say what it is, and equal ones stack (<see cref="SameKind"/>)
    /// </summary>
    internal bool CanStack(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Count > 0 && _itemManager.GetItem(item.ItemId) is { } proto && (proto.Flags & StackableFlag) != 0 &&
               (proto.IsType(EItemType.BLEND) || Array.TrueForAll(item.Sockets, s => s == 0)) &&
               Array.TrueForAll(item.Attributes, a => a.Type == 0);
    }

    /// <summary>Two different stacks of the same item, both plain</summary>
    internal bool CanJoin(ItemInstance a, ItemInstance b) =>
        !ReferenceEquals(a, b) && SameKind(a, b) && CanStack(a) && CanStack(b);

    /// <summary>The one rule of which stacks may join: the same item, mark and fields, and never a dungeon key. <see cref="CanJoin"/>, <see cref="PlanJoins"/> and the bag sort all follow it</summary>
    internal static bool SameKind(ItemInstance a, ItemInstance b) =>
        a.ItemId == b.ItemId && a.Bound == b.Bound && !a.IsKey && !b.IsKey && a.Sockets.AsSpan().SequenceEqual(b.Sockets);

    /// <summary>
    /// How an item would fill the stacks of its kind, in slot order (the original's order): each stack and what it takes,
    /// up to <see cref="MaxStack"/>. A stack that <paramref name="held"/> says is in use is skipped. Changes nothing.
    /// </summary>
    internal List<(ItemInstance Stack, byte Add)> PlanJoins(ItemInstance item, Func<ItemInstance, bool>? held = null)
    {
        var plan = new List<(ItemInstance, byte)>();
        if (Sealed || !CanStack(item)) return plan;
        var left = (int)item.Count;
        foreach (var stack in _items.Where(s => SameKind(s, item) && s.Count < MaxStack).OrderBy(s => s.Position))
        {
            if (left == 0) break;
            if (!CanStack(stack) || held?.Invoke(stack) == true) continue;
            var add = (byte)Math.Min(left, MaxStack - stack.Count);
            plan.Add((stack, add));
            left -= add;
        }

        return plan;
    }

    /// <summary>A free place for the item's own size somewhere in the bag</summary>
    internal bool HasFreeSlotFor(ItemInstance item) => !Sealed && _pages.Any(p => p.HasSpaceFor(item));

    /// <summary>
    /// In memory only (a reward decided before its write): fills the stacks of its kind, then takes the first free slot with
    /// what is left. The stacks it filled are added to <paramref name="joins"/>; <paramref name="item"/> keeps what was not
    /// joined (0: all of it joined and it is not in the bag). False, and nothing changed, when what is left has no slot.
    /// </summary>
    internal bool TryStageStore(ItemInstance item, List<(ItemInstance Stack, byte Add)> joins, Func<ItemInstance, bool>? held = null)
    {
        var plan = PlanJoins(item, held);
        var rest = item.Count - plan.Sum(p => p.Add);
        if (rest > 0 && !HasFreeSlotFor(item)) return false;
        foreach (var (stack, add) in plan)
        {
            stack.Count += add;
            joins.Add((stack, add));
        }

        item.Count = (byte)rest;
        return rest == 0 || TryPlaceFirstFree(item);
    }

    // Items with a write in flight (use, take, place, move, drop, destroy): one place that says so, read by
    // PlayerEntity.IsHeld. Counted, as a flow may hold an item inside another that holds it. Only the tick changes it.
    private readonly Dictionary<ItemInstance, int> _busy = new(ReferenceEqualityComparer.Instance);

    internal bool IsBusy(ItemInstance item) => _busy.ContainsKey(item);

    internal void Mark(ItemInstance item) => _busy[item] = _busy.GetValueOrDefault(item) + 1;

    internal void Unmark(ItemInstance item)
    {
        var left = _busy.GetValueOrDefault(item) - 1;
        if (left > 0) _busy[item] = left;
        else
        {
            _busy.Remove(item);
            Written?.Invoke();
        }
    }

    private bool IsStoredAt(ItemInstance item, uint position) =>
        item.PlayerId == Owner && item.Window == Window && item.Position == position;

    public void RemoveItem(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBeltCell(item.Position))
        {
            EquipmentWindow.RemoveItem(item);
            return;
        }

        var pageSize = _width * _height;
        var page = item.Position / pageSize;
        if (page >= _pages.Length)
        {
            return;
        }

        _items.Remove(item);
        // only the cell that holds this very item is cleared: a stale position never empties the cell of another one
        if (IsInCell(item)) _pages[page].RemoveItem(item.Position - page * pageSize);
    }

    public ItemInstance? GetItem(ushort position)
    {
        var pageSize = _width * _height;
        var page = position / pageSize;
        if (page >= _pages.Length)
        {
            return null;
        }

        return _pages[page].GetItem(position - page * pageSize);
    }

    public bool IsSpaceAvailable(ItemInstance item, ushort position)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBeltCell(position)) return EquipmentWindow.GetItem(position) is null;
        var pageSize = _width * _height;
        var page = position / pageSize;
        if (page >= _pages.Length)
        {
            return false;
        }

        return _pages[page].IsSpaceAvailable(item, position - page * pageSize);
    }

    public void MoveItem(ItemInstance item, ushort fromPosition, ushort position)
    {
        var pageSize = _width * _height;

        var fromPage = fromPosition / pageSize;
        if (fromPage >= _pages.Length)
        {
            Log.Debug("Invalid from position");
            return;
        }

        var toPage = position / pageSize;
        if (toPage >= _pages.Length)
        {
            Log.Debug("Invalid to position");
            return;
        }

        if (!_pages[fromPage].RemoveItem(fromPosition - fromPage * pageSize))
        {
            Log.Debug("Failed to remove item");
        }

        if (!_pages[toPage].Place(item, position - toPage * pageSize))
        {
            Log.Debug("Failed to place item");
        }
    }

    public void SetEquipment(ItemInstance item, ushort position)
    {
        ArgumentNullException.ThrowIfNull(item);
        var equippedSuccesfully = EquipmentWindow.SetItem(item, position);

        // a thing in the belt's bag is not worn
        if (equippedSuccesfully && !IsBeltCell(position))
        {
            OnSlotChanged?.Invoke(this, new SlotChangedEventArgs(item, _itemManager.GetWearSlot(item.ItemId)!.Value));
        }
    }

    public void RemoveEquipment(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var removedSuccessfully = EquipmentWindow.RemoveItem(item);

        if (removedSuccessfully && !IsBeltCell(item.Position))
        {
            OnSlotChanged?.Invoke(this, new SlotChangedEventArgs(null, _itemManager.GetWearSlot(item.ItemId)!.Value));
        }
    }
}