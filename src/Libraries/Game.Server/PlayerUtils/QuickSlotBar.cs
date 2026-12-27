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
    private readonly QuickSlotData?[] _slots = new QuickSlotData?[8];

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

    /// <summary>Queues the bar and completes when it is committed; throws if the database refused it</summary>
    public Task PersistAsync() =>
        _writeBehind?.SaveQuickSlotsCommittedAsync(Player.Player.Id, _slots, _session) ?? Task.CompletedTask;

    public void Send()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (slot is null)
            {
                continue;
            }

            Player.Connection.Send(new QuickBarAddOut
            {
                Position = (byte)i, Slot = new QuickSlot { Position = slot.Position, Type = slot.Type }
            });
        }
    }

    public void Add(byte position, QuickSlotData slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (position >= 8 || !Exists(slot.Type, (byte)slot.Position))
        {
            return;
        }

        _slots[position] = slot;
        Player.Connection.Send(new QuickBarAddOut
        {
            Position = position, Slot = new QuickSlot { Position = slot.Position, Type = slot.Type }
        });
    }

    public void Swap(byte position1, byte position2)
    {
        if (position1 >= 8 || position2 >= 8)
        {
            return;
        }

        var slot1 = _slots[position1];
        var slot2 = _slots[position2];
        _slots[position1] = slot2;
        _slots[position2] = slot1;
        Player.Connection.Send(new QuickBarSwapOut { Position1 = position1, Position2 = position2 });
    }

    /// <summary>The type of a shortcut to an item of the bag (the original's quick slot type 1)</summary>
    public const byte ItemType = 1;

    private const byte SkillType = 2, EmotionType = 3;

    /// <summary>Whether there is such a thing to point at: a cell of the bag, a known skill, any emotion number</summary>
    private bool Exists(byte type, byte position) => type switch
    {
        ItemType => position < Player.Inventory.Size,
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
    /// item that was in a cell. One packet for each shortcut that changed (at most eight).
    /// </summary>
    internal void Follow(Func<ushort, ushort> cellOf)
    {
        ArgumentNullException.ThrowIfNull(cellOf);
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { Type: ItemType } slot) continue;
            var cell = cellOf((ushort)slot.Position);
            if (cell == slot.Position) continue;
            Add((byte)i, new QuickSlotData { Type = slot.Type, Position = (byte)cell });
        }
    }

    public void Remove(byte position)
    {
        if (position >= 8)
        {
            return;
        }

        _slots[position] = null;
        Player.Connection.Send(new QuickBarRemoveOut { Position = position });
    }
}