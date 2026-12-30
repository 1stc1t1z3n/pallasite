using System.Collections.Immutable;
using EnumsNET;
using Microsoft.EntityFrameworkCore;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game.Packets.General;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PlayerUtils;

public class QuickSlotBar : IQuickSlotBar
{
    private readonly WriteBehindQueue? _writeBehind;
    private readonly PlayerSession? _session;
    private readonly GameDbContext _db;
    public IPlayerEntity Player { get; }
    public ImmutableArray<QuickSlotData?> Slots => [.. _slots];
    private readonly QuickSlotData?[] _slots = new QuickSlotData?[Places];
    // the item each shortcut to the bag was last seen on: how a change of cell is told from a new item in the cell
    private readonly ItemInstance?[] _seen = new ItemInstance?[Places];

    /// <summary>
    /// The classic bar: four pages the player turns (Shift+1 to Shift+4) of eight places (1 to 4 and F1 to F4). A place is
    /// counted through the pages: page * 8 + place on the page.
    /// </summary>
    public const int Places = 4 * 8;

    public QuickSlotBar(PlayerEntity player, GameDbContext db, WriteBehindQueue? writeBehind = null,
        PlayerSession? session = null)
    {
        _writeBehind = writeBehind;
        _session = session;
        _db = db;
        Player = player;
    }

    public async Task LoadAsync()
    {
        // Always the database: the write-behind queue has committed the last logout before a login can load
        var dbSlots = await _db.PlayerQuickSlots
            .AsNoTracking()
            .Where(x => x.PlayerId == Player.Player.Id)
            .ToDictionaryAsync(x => x.Slot);

        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i] = dbSlots.TryGetValue((byte)i, out var dbSlot) && Exists(dbSlot.Type, dbSlot.Value)
                ? new QuickSlotData { Type = dbSlot.Type, Position = dbSlot.Value }
                : null;
        }
    }

    private void LookAgain() => (Player as PlayerEntity)?.LookAtQuickBar();

    /// <summary>Queues the bar and completes when it is committed; throws if the database refused it</summary>
    public Task PersistAsync()
    {
        Reconcile(); // what moved since the last tick
        return _writeBehind?.SaveQuickSlotsCommittedAsync(Player.Player.Id, _slots, _session) ?? Task.CompletedTask;
    }

    public void Send()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not null) SendPlace((byte)i);
        }
    }

    /// <summary>
    /// What the server holds at this place: the shortcut, or that there is none. Also the answer to a change that is
    /// refused, or the client would show one the server does not have until the next login.
    /// </summary>
    private void SendPlace(byte position)
    {
        if (position < _slots.Length && _slots[position] is { } slot)
        {
            Player.Connection.Send(new QuickBarAddOut
            {
                Position = position, Slot = new QuickSlot { Position = slot.Position, Type = slot.Type }
            });
        }
        else
        {
            Player.Connection.Send(new QuickBarRemoveOut { Position = position });
        }
    }

    public void Add(byte position, QuickSlotData slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (position < Places && Exists(slot.Type, (byte)slot.Position))
        {
            // a thing is on the bar once: it leaves its other places first. Only for one that is taken: a refusal changes nothing
            for (byte i = 0; i < Places; i++)
            {
                if (i != position && _slots[i] is { } other && other.Type == slot.Type && other.Position == slot.Position) Remove(i);
            }

            LookAgain();
            _slots[position] = slot;
            _seen[position] = slot.Type == ItemType ? At((ushort)slot.Position) : null;
        }

        SendPlace(position);
    }

    public void Swap(byte position1, byte position2)
    {
        if (position1 >= Places || position2 >= Places)
        {
            SendPlace(position1);
            SendPlace(position2);
            return;
        }

        var slot1 = _slots[position1];
        var slot2 = _slots[position2];
        LookAgain();
        _slots[position1] = slot2;
        _slots[position2] = slot1;
        (_seen[position1], _seen[position2]) = (_seen[position2], _seen[position1]);
        Player.Connection.Send(new QuickBarSwapOut { Position1 = position1, Position2 = position2 });
    }

    /// <summary>The type of a shortcut to an item of the bag (the original's quick slot type 1)</summary>
    public const byte ItemType = 1;

    private const byte SkillType = 2, EmotionType = 3;

    /// <summary>What lies in a cell a shortcut can point at: of the bag, or of the belt's own</summary>
    private ItemInstance? At(ushort cell) => Player.Inventory is Inventory bag && bag.IsBeltCell(cell)
        ? bag.EquipmentWindow.GetItem(cell)
        : Player.Inventory.GetItem(cell);

    /// <summary>Whether there is such a thing to point at: a cell of the bag, a known skill, any emotion number</summary>
    private bool Exists(byte type, byte position) => type switch
    {
        ItemType => position < Player.Inventory.Size || Player.Inventory is Inventory bag && bag.IsBeltCell(position),
        SkillType => position != 0 && (ESkill)position != ESkill.SKILL_MAX && ((ESkill)position).IsDefined(),
        EmotionType => position != 0, // the client's own list: the server never acts on the number
        _ => false,
    };

    /// <summary>The shortcuts to the item that was in this cell of the bag are removed and the client is told</summary>
    internal void ClearItemAt(ushort cell)
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { Type: ItemType } slot && slot.Position == cell) Remove((byte)i);
        }
    }

    /// <summary>
    /// The shortcuts to items of the bag follow them to another cell (the sort): <paramref name="cellOf"/> gives the new cell of the
    /// item that was in a cell. One packet for each shortcut that changed.
    /// </summary>
    internal void Follow(Func<ushort, ushort> cellOf)
    {
        ArgumentNullException.ThrowIfNull(cellOf);
        LookAgain();
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { Type: ItemType } slot) continue;
            _seen[i] = null; // the sort says where each goes: what lies there is seen anew
            var cell = cellOf((ushort)slot.Position);
            if (cell == slot.Position) continue;
            // not an Add: two items that change cells would take each other off the bar on the way
            _slots[i] = new QuickSlotData { Type = slot.Type, Position = (byte)cell };
            SendPlace((byte)i);
        }
    }

    /// <summary>
    /// Once a tick, and only after the bag or the bar changed: each shortcut to an item of the bag goes where its item went and goes away with it. Here and not where
    /// cells are written, since a move takes an item out of one cell and puts it in the next with a write between.
    /// One whose item was put on in place of a worn piece stays, on the piece taken off (players swap weapons with a key).
    /// </summary>
    internal void Reconcile()
    {
        if (Player.Inventory is not Inventory bag || bag.Sealed || bag.AnyBusy) return;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { Type: ItemType } slot) continue;
            var there = At((ushort)slot.Position);
            var seen = _seen[i];
            if (ReferenceEquals(there, seen)) continue;
            if (seen is null) _seen[i] = there;
            else if (bag.IsInCell(seen)) MoveTo(i, seen);
            else if (there is not null && seen.Position >= bag.Size && ReferenceEquals(bag.EquipmentWindow.GetItem((ushort)seen.Position), seen)) _seen[i] = there;
            else Remove((byte)i);
        }
    }

    /// <summary>A pile was used up or stacked away: its shortcut goes on to <paramref name="next"/>, another pile of the same item</summary>
    internal void GoOn(ItemInstance gone, ItemInstance next)
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { Type: ItemType } slot && slot.Position == gone.Position) MoveTo(i, next);
        }
    }

    /// <summary>The shortcut goes to the item's cell; another one there goes, unless its own item is elsewhere in the bag (it follows)</summary>
    private void MoveTo(int place, ItemInstance item)
    {
        if (item.Position > byte.MaxValue)
        {
            Remove((byte)place); // a cell the client's bar cannot name
            return;
        }

        var cell = (byte)item.Position;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (i == place || _slots[i] is not { Type: ItemType } other || other.Position != cell) continue;
            if (_seen[i] is { } its && !ReferenceEquals(its, item) && ((Inventory)Player.Inventory).IsInCell(its)) continue;
            Remove((byte)i); // a thing is on the bar once, and what pointed at the cell before goes
        }

        _slots[place] = new QuickSlotData { Type = ItemType, Position = cell };
        _seen[place] = item;
        SendPlace((byte)place);
    }

    public void Remove(byte position)
    {
        if (position < Places)
        {
            LookAgain();
            _slots[position] = null;
            _seen[position] = null;
        }
        SendPlace(position);
    }
}