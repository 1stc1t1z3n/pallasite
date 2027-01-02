using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Sash;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The sash window of one player (F2-04), with the original's rules (from opening the window to refining the materials):
/// an NPC opens it for a combination (two sashes of a grade into the next one) or an absorption (a weapon or a body
/// armour into a sash), the client puts two items in it and asks to refine. The client only names cells: every rule
/// is checked again when it refines (the items may have moved since), the gold and the draw are the server's, and
/// the result reaches the database in one unit (<see cref="PlayerEntity.UseOneOnAsync"/>).
/// </summary>
// The state is changed by this player's packets and by Die, all on the tick since S1-60 step 3 (ADR-001); a refine
// waiting for the database lets the tick go, so Die can still close the window between its steps.
internal sealed class SashWindow(IItemManager items, int cap)
{
    /// <summary>How far from the NPC the window works; the original does not check (the client closes at 1000)</summary>
    internal const int MAX_DISTANCE = 2000;

    internal const byte ANY_SLOT = 255;
    private const int SUCCEEDED = 100, ABSORBED = 1;

    private readonly ItemInstance?[] _materials = new ItemInstance?[2];
    private IEntity? _npc;
    private bool _combination;

    public bool IsOpen => _npc is not null;

    /// <summary>The item is in the window: it can't be moved, used, dropped, sold or given until it comes out</summary>
    public bool Holds(ItemInstance item) =>
        ReferenceEquals(_materials[0], item) || ReferenceEquals(_materials[1], item);

    public void Open(PlayerEntity player, IEntity npc, bool combination)
    {
        if (IsOpen)
        {
            player.SendText(Texts.Upgrade.SashWindowOpen);
            return;
        }

        if (player.Trade is not null)
        {
            player.SayWhy(Texts.Refusal.Trade);
            return;
        }

        if (player.MountVnum != 0)
        {
            player.SendText(Texts.Horse.NotInTheSaddle);
            return;
        }

        if (!Near(player, npc))
        {
            player.SayWhy(Texts.Refusal.TooFar);
            return;
        }

        (_npc, _combination) = (npc, combination);
        Clear();
        player.Connection.Send(Reply(SashEvent.Open));
    }

    public void Close(PlayerEntity player)
    {
        if (!IsOpen)
        {
            return;
        }

        player.Connection.Send(Reply(SashEvent.Close));
        _npc = null;
        Clear();
    }

    public void Add(PlayerEntity player, WindowType window, ushort cell, byte slot)
    {
        if (!CanAct(player))
        {
            SayWhyNot(player);
            return;
        }

        if (slot == ANY_SLOT)
        {
            slot = (byte)(_materials[0] is null ? 0 : 1);
        }

        if (slot > 1 || _materials[slot] is not null || slot == 1 && _materials[0] is null ||
            player.GetItem(window, cell) is not { } item || player.IsHeld(item))
        {
            return;
        }

        if (Refusal(player, slot, item) is { } refusal)
        {
            player.SendText(refusal);
            return;
        }

        _materials[slot] = item;
        var (vnum, min, max) = Result(player);
        var reply = Reply(SashEvent.Added);
        (reply.Slot, reply.ItemWindow, reply.ItemCell) = (slot, window, cell);
        reply.Price = Price(player);
        (reply.ResultVnum, reply.MinAbsorption, reply.MaxAbsorption) = (vnum, (uint)min, (uint)max);
        player.Connection.Send(reply);
    }

    /// <summary>Takes slot 1 out, or both with slot 0 (the client clears both too)</summary>
    public void Remove(PlayerEntity player, byte slot)
    {
        if (!IsOpen || slot > 1)
        {
            return;
        }

        if (slot == 0) Clear();
        else _materials[1] = null;

        var reply = Reply(SashEvent.Removed);
        (reply.Slot, reply.Price) = (slot, Price(player));
        player.Connection.Send(reply);
    }

    public async Task RefineAsync(PlayerEntity player)
    {
        if (!CanAct(player))
        {
            SayWhyNot(player);
            return;
        }

        if (_materials is not [{ } sash, { } other] ||
            Refusal(player, 0, sash) is not null || Refusal(player, 1, other) is not null ||
            items.GetItem(sash.ItemId) is not { } proto)
        {
            return;
        }

        if (_combination)
        {
            await CombineAsync(player, sash, proto, other);
        }
        else
        {
            await AbsorbAsync(player, sash, proto, other);
        }
    }

    private async Task CombineAsync(PlayerEntity player, ItemInstance sash, ItemData proto, ItemInstance other)
    {
        var grade = Sash.Grade(proto);
        var price = Sash.CombinePrice(grade);
        if (player.YangBusy)
        {
            player.SendText(Texts.Market.Busy);
            return;
        }

        if (player.GetPoint(EPoint.GOLD) < price)
        {
            player.SendText(Texts.Upgrade.NotEnoughYang);
            return;
        }

        var success = player.RollInclusive(1, 100) <= Sash.CombineChance(grade);
        var (vnum, min, max) = Result(player);
        var sockets = (int[])sash.Sockets.Clone();
        if (success)
        {
            sockets[Sash.ABSORPTION_SOCKET] = Math.Min(min == max ? min : player.RollInclusive(min + 1, max),
                cap);
        }

        // Success: the first sash becomes the result (same cell, bonuses and absorbed item), the second goes.
        // Failure: only the second goes. The gold is charged either way.
        await player.UseOneOnAsync(other, sash, sockets, sash.Attributes, success ? vnum : 0, price);
        _materials[1] = null;
        if (success)
        {
            player.SendSpecialEffect(ESpecialEffect.SASH_COMBINED);
            _materials[0] = null;
            if (grade == 4) player.SendText(Texts.Upgrade.NewAbsorption, sockets[0]);
            else player.SendText(Texts.Upgrade.SashSucceeded);
        }
        else
        {
            if (grade == 4) player.SendText(Texts.Upgrade.NewAbsorption, Sash.Absorption(sash, proto, cap));
            else player.SendText(Texts.Upgrade.SashFailed);
        }

        var reply = Reply(SashEvent.Refined);
        (reply.Price, reply.MaxAbsorption) = (price, success ? (uint)SUCCEEDED : 0);
        player.Connection.Send(reply);
    }

    private async Task AbsorbAsync(PlayerEntity player, ItemInstance sash, ItemData proto, ItemInstance other)
    {
        var sockets = (int[])sash.Sockets.Clone();
        // written now when the sash has none yet (its grade's, capped); one it has stays as stored, also above the cap:
        // the cap cuts what is read, never what is kept
        if (sockets[Sash.ABSORPTION_SOCKET] <= 0) sockets[Sash.ABSORPTION_SOCKET] = Sash.Absorption(sash, proto, cap);
        sockets[Sash.ABSORBED_SOCKET] = (int)other.ItemId;
        var bonuses = new ItemAttribute[ItemInstance.ATTRIBUTE_COUNT];
        for (var i = 0; i < bonuses.Length; i++)
        {
            var b = other.Attributes.ElementAtOrDefault(i);
            bonuses[i] = b.Value < 0 ? b with { Value = 0 } : b; // negatives do not pass
        }

        await player.UseOneOnAsync(other, sash, sockets, bonuses); // free, as the original
        Clear();
        player.SendText(Texts.Upgrade.SashSucceeded);
        var reply = Reply(SashEvent.Refined);
        (reply.Slot, reply.MaxAbsorption) = (ANY_SLOT, ABSORBED);
        player.Connection.Send(reply);
    }

    /// <summary>Why the item can't be in this slot (null: it can), checked on add and again on refine</summary>
    private Text? Refusal(PlayerEntity player, int slot, ItemInstance item)
    {
        if (item.Window != WindowType.INVENTORY || item.Position >= player.Inventory.Size ||
            item.PlayerId != player.Player.Id ||
            !ReferenceEquals(player.Inventory.GetItem((ushort)item.Position), item) || player.IsExpired(item) ||
            items.GetItem(item.ItemId) is not { } proto)
        {
            return Text.None; // not in this player's bag (moved, gone, equipped); Add refuses one already in the window
        }

        if (slot == 1 && !_combination)
        {
            return Sash.CanBeAbsorbed(proto) ? null : Texts.Upgrade.AbsorbOnlyWeaponsArmour;
        }

        if (!Sash.IsSash(proto))
        {
            return Text.None;
        }

        if (_combination)
        {
            if (slot == 1 && items.GetItem(_materials[0]!.ItemId) is { } first &&
                Sash.Grade(first) != Sash.Grade(proto))
            {
                return Texts.Upgrade.SameGradeOnly;
            }

            return Sash.Absorption(item, proto, cap) >= cap
                ? Texts.Upgrade.MaxAbsorption
                : null;
        }

        return item.Sockets[Sash.ABSORBED_SOCKET] != 0 ? Texts.Upgrade.AlreadyAbsorbed : null;
    }

    /// <summary>The result the window shows once both items are in: vnum and absorption range</summary>
    private (uint Vnum, int Min, int Max) Result(PlayerEntity player)
    {
        if (_materials is not [{ } sash, not null] || items.GetItem(sash.ItemId) is not { } proto)
        {
            return default;
        }

        var current = Sash.Absorption(sash, proto, cap);
        if (!_combination)
        {
            return (sash.ItemId, current, current);
        }

        var grade = Sash.Grade(proto);
        var vnum = grade < 4 && items.GetItem(sash.ItemId + 1) is not null ? sash.ItemId + 1 : sash.ItemId;
        var (min, max) = Sash.CombineAbsorption(grade, current, cap);
        return (vnum, min, max);
    }

    // The combination's price, by the first sash; the absorption is free
    private uint Price(PlayerEntity player) =>
        _combination && _materials[0] is { } sash && items.GetItem(sash.ItemId) is { } proto
            ? Sash.CombinePrice(Sash.Grade(proto))
            : 0;

    private bool CanAct(PlayerEntity player) =>
        _npc is { } npc && !player.Dead && player.CurrentQuest is null && Near(player, npc);

    /// <summary>The text when <see cref="CanAct"/> says no; a window that is not open has none</summary>
    private void SayWhyNot(PlayerEntity player)
    {
        if (_npc is not { } npc) return;
        player.SayWhy(player.Dead ? Texts.Refusal.Dead : !Near(player, npc) ? Texts.Refusal.TooFar : Texts.Refusal.Window);
    }

    private static bool Near(PlayerEntity player, IEntity npc) =>
        npc.Map == player.Map && player.DistanceTo(npc) <= MAX_DISTANCE;

    private SashReply Reply(SashEvent e) => new() { Event = e, Combination = (byte)(_combination ? 1 : 0) };

    private void Clear() => (_materials[0], _materials[1]) = (null, null);
}
