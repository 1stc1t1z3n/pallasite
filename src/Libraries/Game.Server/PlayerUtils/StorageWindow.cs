using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets.Storage;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The storage (safebox) window of one player (S2-60): kept per ACCOUNT, opened at the storekeeper NPC, protected by
/// a password the player sets. The client only names cells and sends the password in a chat line; the item is the one
/// the server has at that cell, and every rule is checked again on each action.
///
/// Every change is database first: the rows move in one write unit (the bag's row and the storage's row together, so
/// an item is in exactly one of them), memory follows only when the unit is committed. A refused unit changes
/// nothing. One action at a time (<see cref="_busy"/>); one open storage per account (<see cref="Holders"/>).
/// </summary>
// All state changes happen on the tick (ADR-001). An action waiting for the database lets the tick go, so Close can
// run between its steps: <see cref="_epoch"/> tells the continuation that the window it started in is gone.
internal sealed class StorageWindow(IItemManager items, TimeProvider time, ILogger logger)
{
    /// <summary>How far from the NPC the window works; checked on every action</summary>
    internal const int MAX_DISTANCE = 2000;

    internal const int Columns = 5, RowsPerPage = 9, MaxPages = 3, MaxStack = 200;
    internal const int MaxWrongTries = 5;
    internal static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    private const uint STACKABLE = 1 << 2; // the item flag of stackable items

    private enum State { Closed, Asking, Open }

    // One open storage per account; a holder that is gone without closing does not keep it
    private static readonly Dictionary<Guid, (StorageWindow Window, PlayerEntity Player)> Holders = new();

    private State _state;
    private IEntity? _npc;
    private Guid _account;
    private StorageSettingsData _settings = StorageSettingsData.Default;
    private ItemInstance?[] _cells = [];
    private int _epoch;
    private bool _busy;

    public bool IsOpen => _state == State.Open;

    /// <summary>Asking for the password or open: no trade, shop or window of an NPC meanwhile</summary>
    public bool IsActive => _state != State.Closed;

    internal int Rows => _cells.Length / Columns;

    // ---- opening and closing

    public void Open(PlayerEntity player, IEntity npc)
    {
        if (player.Connection.AccountId is not { } account || player.WriteBehind is null ||
            player.StorageRepository is null)
        {
            player.SendText(Texts.StorageNotAvailable);
            return;
        }

        if (!CanStart(player) || !Near(player, npc))
        {
            player.SendText(Texts.StorageNotNow);
            return;
        }

        if (IsOpen) return;
        if (!TryHold(account, player))
        {
            player.SendText(Texts.StorageOpenElsewhere);
            return;
        }

        (_state, _npc, _account) = (State.Asking, npc, account);
        _epoch++;
        _cells = [];
        player.SendChatCommand("ShowMeSafeboxPassword");
    }

    /// <summary>Closes it (no-op when closed). <paramref name="notify"/>: tell the client to close its window.</summary>
    public void Close(PlayerEntity player, bool notify = true)
    {
        if (_state == State.Closed) return;

        _state = State.Closed;
        _epoch++;
        _npc = null;
        _cells = [];
        _checking = false;
        lock (Holders)
        {
            if (Holders.TryGetValue(_account, out var holder) && ReferenceEquals(holder.Window, this))
            {
                Holders.Remove(_account);
            }
        }

        if (notify) player.SendChatCommand("CloseSafebox");
    }

    private bool TryHold(Guid account, PlayerEntity player)
    {
        lock (Holders)
        {
            if (Holders.TryGetValue(account, out var holder) && !ReferenceEquals(holder.Window, this) &&
                holder.Window.IsActive && !holder.Player.IsGone)
            {
                return false;
            }

            Holders[account] = (this, player);
            return true;
        }
    }

    private static bool CanStart(PlayerEntity p) =>
        p.CanKeepTrade && p.Trade is null && p.Shop is null && !p.SashWindow.IsOpen && p.PendingTrades == 0 &&
        !p.RewardPending;

    private static bool Near(PlayerEntity player, IEntity npc) =>
        npc.Map == player.Map && player.DistanceTo(npc) <= MAX_DISTANCE;

    /// <summary>Open, nothing in flight, and everything a storage action needs still true now</summary>
    private bool Ready(PlayerEntity p) =>
        IsOpen && !_busy && _npc is { } npc && Near(p, npc) && p.CanReceiveReward && p.Trade is null &&
        p.Shop is null && p.PendingTrades == 0;

    // ---- password

    private bool _checking;

    /// <summary>The chat line <c>/safebox_password</c>: the client's answer to <c>ShowMeSafeboxPassword</c></summary>
    public async Task PasswordAsync(PlayerEntity p, string password)
    {
        if (_state != State.Asking || _checking || _npc is not { } npc) return;
        if (!Near(p, npc) || !p.CanReceiveReward || !CanStart(p))
        {
            Close(p);
            return;
        }

        _checking = true;
        var epoch = _epoch;
        try
        {
            StorageContent content;
            try
            {
                content = await p.StorageRepository!.GetAsync(_account);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Reading the storage of an account failed");
                if (epoch == _epoch)
                {
                    p.SendText(Texts.StorageFailed);
                    Close(p);
                }

                return;
            }

            if (epoch != _epoch) return;
            var settings = content.Settings;
            var now = time.GetUtcNow().UtcDateTime;
            if (settings.LockedUntil is { } until && until > now)
            {
                p.Connection.Send(new SafeboxWrongPassword());
                p.SendText(Texts.StorageLocked, Math.Max(1, (int)Math.Ceiling((until - now).TotalMinutes)));
                Close(p);
                return;
            }

            var ok = StoragePassword.IsValid(password) && await StoragePassword.VerifyAsync(settings.PasswordHash, password);
            if (epoch != _epoch) return;
            if (!ok)
            {
                await WrongAsync(p, settings, epoch);
                return;
            }

            if (settings.FailedTries != 0 || settings.LockedUntil is not null)
            {
                settings = settings with { FailedTries = 0, LockedUntil = null };
                if (!await SaveSettingsAsync(p, settings, epoch)) return;
            }

            _settings = settings;
            Load(content.Items);
            _state = State.Open;
            SendAll(p);
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>A wrong password: counted in the database (a restart does not forget it), the window stays closed</summary>
    private async Task WrongAsync(PlayerEntity p, StorageSettingsData settings, int epoch)
    {
        var tries = settings.FailedTries + 1;
        var locked = tries >= MaxWrongTries;
        var next = settings with
        {
            FailedTries = locked ? 0 : tries,
            LockedUntil = locked ? time.GetUtcNow().UtcDateTime + LockTime : settings.LockedUntil,
        };
        var saved = await SaveSettingsAsync(p, next, epoch, closeOnFailure: false);
        if (epoch != _epoch) return;
        p.Connection.Send(new SafeboxWrongPassword());
        if (!saved) p.SendText(Texts.StorageFailed);
        else if (locked) p.SendText(Texts.StorageLocked, (int)LockTime.TotalMinutes);
        Close(p);
    }

    private async Task<bool> SaveSettingsAsync(PlayerEntity p, StorageSettingsData settings, int epoch,
        bool closeOnFailure = true)
    {
        try
        {
            await p.WriteBehind!.SaveStorageSettingsCommittedAsync(_account, settings, p.Player.Id, p.Session);
            return true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            if (closeOnFailure && epoch == _epoch)
            {
                p.SendText(Texts.StorageFailed);
                Close(p);
            }

            return false;
        }
    }

    /// <summary>The chat line <c>/safebox_change_password old new</c></summary>
    public async Task ChangePasswordAsync(PlayerEntity p, string oldPassword, string newPassword)
    {
        if (!Ready(p) || _checking) return;
        if (!StoragePassword.IsValid(newPassword))
        {
            p.SendText(Texts.StorageBadPassword, StoragePassword.MaxLength);
            return;
        }

        _checking = true;
        _busy = true;
        var epoch = _epoch;
        try
        {
            var ok = StoragePassword.IsValid(oldPassword) &&
                     await StoragePassword.VerifyAsync(_settings.PasswordHash, oldPassword);
            if (epoch != _epoch) return;
            if (!ok)
            {
                var settings = _settings;
                _busy = false;
                await WrongAsync(p, settings, epoch);
                return;
            }

            var hash = await StoragePassword.HashAsync(newPassword);
            if (epoch != _epoch) return;
            var next = _settings with { PasswordHash = hash, FailedTries = 0, LockedUntil = null };
            if (!await SaveSettingsAsync(p, next, epoch)) return;
            if (epoch != _epoch) return;
            _settings = next;
            p.SendText(Texts.StoragePasswordChanged);
        }
        finally
        {
            _checking = false;
            _busy = false;
        }
    }

    // ---- the grid

    private void Load(IReadOnlyList<ItemInstance> stored)
    {
        _cells = new ItemInstance?[Math.Clamp((int)_settings.Pages, 1, MaxPages) * RowsPerPage * Columns];
        foreach (var item in stored)
        {
            if (items.GetItem(item.ItemId) is not { } proto || !Fits(item.Position, SizeOf(proto), null))
            {
                logger.LogWarning("An item of a storage does not fit its cell {Cell} and is not shown", item.Position);
                continue;
            }

            Put(item, item.Position);
        }
    }

    private static int SizeOf(ItemData proto) => Math.Max(proto.Size, (byte)1);

    /// <summary>The item (size in rows) fits with its top cell at <paramref name="cell"/>, every cell free (or its own)</summary>
    private bool Fits(uint cell, int size, ItemInstance? own)
    {
        if (cell >= _cells.Length) return false;
        for (var i = 0; i < size; i++)
        {
            var at = cell + (uint)(i * Columns);
            if (at >= _cells.Length) return false;
            if (_cells[at] is { } other && !ReferenceEquals(other, own)) return false;
        }

        return true;
    }

    private void Put(ItemInstance item, uint cell)
    {
        var size = SizeOf(items.GetItem(item.ItemId)!);
        for (var i = 0; i < size; i++) _cells[cell + i * Columns] = item;
        item.Position = cell;
    }

    private void Take(ItemInstance item)
    {
        for (var i = 0; i < _cells.Length; i++)
        {
            if (ReferenceEquals(_cells[i], item)) _cells[i] = null;
        }
    }

    private ItemInstance? At(uint cell) =>
        cell < _cells.Length && _cells[cell] is { } item && item.Position == cell ? item : null;

    // ---- the client

    private void SendAll(PlayerEntity p)
    {
        p.Connection.Send(new SafeboxSize { WindowSize = (byte)Rows });
        foreach (var item in _cells.Where((x, i) => x is not null && x.Position == i).Distinct()) SendItem(p, item!);
        p.Connection.Send(new SafeboxMoneyChange { Money = 0 }); // yang does not move through the storage
    }

    private void SendItem(PlayerEntity p, ItemInstance item)
    {
        var proto = items.GetItem(item.ItemId);
        var packet = new SafeboxSetItem
        {
            Window = (byte)WindowType.INVENTORY, Position = (ushort)item.Position, ItemId = item.ItemId,
            Count = item.Count, Flags = proto?.Flags ?? 0, AntiFlags = proto?.AntiFlags ?? 0,
        };
        item.Sockets.AsSpan(0, ItemInstance.SOCKET_COUNT).CopyTo(packet.Sockets);
        for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
        {
            packet.Bonuses[i].BonusId = item.Attributes[i].Type;
            packet.Bonuses[i].Value = item.Attributes[i].Value;
        }

        p.Connection.Send(packet);
    }

    // ---- check in: bag to storage

    public async Task CheckinAsync(PlayerEntity p, SafeboxCheckin packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!Ready(p)) return;

        var (window, position) = p.ToInternalItemPosition(packet.Window, packet.Position);
        if (window != WindowType.INVENTORY || position >= p.Inventory.Size ||
            p.Inventory.GetItem(position) is not { } item || item.Position != position || p.IsHeld(item))
        {
            return; // the equipment, an empty cell or an item with something in flight
        }

        if (items.GetItem(item.ItemId) is not { } proto) return;
        if ((proto.AntiFlags & (uint)EAntiFlags.SAFEBOX) != 0)
        {
            p.SendText(Texts.StorageCannotStore);
            return;
        }

        var slot = packet.StoragePosition;
        if (!Fits(slot, SizeOf(proto), null)) return; // out of the size, or taken

        _busy = true;
        var epoch = _epoch;
        p.Bag.Mark(item);
        var done = false;
        try
        {
            using var move = MoveScope.Begin(MoveReason.StorageDeposit);
            using var unit = p.BeginWriteUnit();
            p.QueueItemDelete(item);
            p.WriteBehind!.SaveStorageItem(_account, item, slot, p.Player.Id, p.Session);
            await unit.CommitAsync();
            done = true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            p.SendText(Texts.StorageFailed);
        }
        finally
        {
            p.Bag.Unmark(item);
            _busy = false;
        }

        if (!done) return;

        // The row is in the storage now: the bag lets go of it, whatever happened to the window meanwhile
        var oldPosition = (ushort)item.Position;
        p.RemoveItem(item);
        p.SendRemoveItem(item.Window, oldPosition);
        item.PlayerId = 0;
        if (epoch == _epoch && IsOpen && Fits(slot, SizeOf(proto), null))
        {
            Put(item, slot);
            SendItem(p, item);
        }

        await ForgetAsync(p, item);
    }

    // ---- check out: storage to bag

    public async Task CheckoutAsync(PlayerEntity p, SafeboxCheckout packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!Ready(p)) return;

        var (window, position) = p.ToInternalItemPosition(packet.Window, packet.Position);
        if (At(packet.StoragePosition) is not { } item || window != WindowType.INVENTORY ||
            position >= p.Inventory.Size || !p.IsSpaceAvailable(item, WindowType.INVENTORY, packet.Position))
        {
            return;
        }

        var slot = item.Position;
        (item.PlayerId, item.Window, item.Position) = (p.Player.Id, WindowType.INVENTORY, position);
        if (!p.Bag.PutBack(item) || item.Position != position)
        {
            if (item.Position != position) p.Inventory.RemoveItem(item); // took another cell: the cell asked for was not free
            (item.PlayerId, item.Position) = (0, slot);
            p.SendText(Texts.StorageBagFull);
            return;
        }

        _busy = true;
        var epoch = _epoch;
        p.Bag.Mark(item);
        var done = false;
        try
        {
            using var move = MoveScope.Begin(MoveReason.StorageWithdraw);
            using var unit = p.BeginWriteUnit();
            p.WriteBehind!.DeleteStorageItem(_account, item.Id, p.Player.Id, p.Session);
            p.QueueItem(item);
            await unit.CommitAsync();
            done = true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            p.SendText(Texts.StorageFailed);
        }
        finally
        {
            p.Bag.Unmark(item);
            _busy = false;
        }

        if (!done)
        {
            p.Inventory.RemoveItem(item); // nothing was written: the item stays in the storage
            (item.PlayerId, item.Position) = (0, slot);
            return;
        }

        p.SendItem(item);
        if (epoch == _epoch && IsOpen)
        {
            Take(item);
            p.Connection.Send(new SafeboxDelItem { Position = (byte)slot });
        }

        await ForgetAsync(p, item);
    }

    // ---- move inside the storage

    public async Task MoveAsync(PlayerEntity p, SafeboxItemMove packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!Ready(p)) return;
        if (packet.FromWindow != WindowType.INVENTORY || packet.ToWindow != WindowType.INVENTORY) return;
        if (At(packet.FromPosition) is not { } item || packet.FromPosition == packet.ToPosition ||
            packet.ToPosition >= _cells.Length || items.GetItem(item.ItemId) is not { } proto)
        {
            return;
        }

        var count = packet.Count == 0 ? item.Count : packet.Count;
        if (count > item.Count) return;

        var from = item.Position;
        var to = (uint)packet.ToPosition;
        var other = _cells[to];
        var stackable = (proto.Flags & STACKABLE) != 0;
        var saves = new List<(ItemInstance Item, uint Cell)>();
        var deletes = new List<ItemInstance>();
        ItemInstance? created = null;
        byte mergedInto = 0, mergedFrom = 0; // new counts, when stacks merge
        if (other is not null)
        {
            // only a stack onto the same stack
            if (ReferenceEquals(other, item) || other.Position != to || other.ItemId != item.ItemId || !stackable ||
                other.Count >= MaxStack)
            {
                return;
            }

            var moved = Math.Min((int)count, MaxStack - other.Count);
            mergedInto = (byte)(other.Count + moved);
            mergedFrom = (byte)(item.Count - moved);
            saves.Add((Clone(other, mergedInto, Guid.Empty), other.Position));
            if (mergedFrom == 0) deletes.Add(item);
            else saves.Add((Clone(item, mergedFrom, Guid.Empty), from));
        }
        else if (count == item.Count)
        {
            if (!Fits(to, SizeOf(proto), item)) return;
            saves.Add((item, to));
        }
        else
        {
            // part of a stack to an empty cell: a new item of its own
            if (!stackable || !Fits(to, SizeOf(proto), item)) return;
            created = Clone(item, count, Guid.NewGuid());
            saves.Add((created, to));
            saves.Add((Clone(item, (byte)(item.Count - count), Guid.Empty), from));
        }

        _busy = true;
        var epoch = _epoch;
        var done = false;
        try
        {
            using var unit = p.BeginWriteUnit();
            foreach (var (save, cell) in saves)
            {
                p.WriteBehind!.SaveStorageItem(_account, save, cell, p.Player.Id, p.Session);
            }

            foreach (var gone in deletes) p.WriteBehind!.DeleteStorageItem(_account, gone.Id, p.Player.Id, p.Session);
            await unit.CommitAsync();
            done = true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            p.SendText(Texts.StorageFailed);
        }
        finally
        {
            _busy = false;
        }

        if (!done || epoch != _epoch || !IsOpen) return;

        if (other is not null)
        {
            other.Count = mergedInto;
            SendItem(p, other);
            if (mergedFrom == 0)
            {
                Take(item);
                p.Connection.Send(new SafeboxDelItem { Position = (byte)from });
            }
            else
            {
                item.Count = mergedFrom;
                SendItem(p, item);
            }
        }
        else if (created is null)
        {
            Take(item);
            p.Connection.Send(new SafeboxDelItem { Position = (byte)from });
            Put(item, to);
            SendItem(p, item);
        }
        else
        {
            item.Count -= count;
            SendItem(p, item);
            Put(created, to);
            SendItem(p, created);
        }
    }

    private static ItemInstance Clone(ItemInstance item, byte count, Guid id) => new()
    {
        Id = id == Guid.Empty ? item.Id : id, PlayerId = 0, ItemId = item.ItemId, Window = WindowType.INVENTORY,
        Position = item.Position, Count = count, Sockets = [.. item.Sockets], Attributes = [.. item.Attributes],
    };

    private static async Task ForgetAsync(PlayerEntity p, ItemInstance item)
    {
        try
        {
            await p.ForgetCachedItemAsync(item);
        }
        catch (Exception)
        {
            // best effort: the database is the truth
        }
    }

    // ---- the chat lines

    /// <summary>
    /// The storage lines of the client (<c>/safebox_password</c>, <c>/safebox_close</c>, <c>/safebox_change_password</c>
    /// and the item shop ones): taken before the command parser, so the password is never parsed as an option nor
    /// reaches a log. False: not a storage line.
    /// </summary>
    public async Task<bool> HandleLineAsync(PlayerEntity p, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;

        switch (words[0])
        {
            case "/safebox_password":
                if (words.Length == 2) await PasswordAsync(p, words[1]);
                else if (_state == State.Asking) await PasswordAsync(p, "");
                return true;
            case "/safebox_close":
                Close(p); // the client closes its window only when the server answers with its close command
                return true;
            case "/safebox_change_password":
                if (words.Length == 3) await ChangePasswordAsync(p, words[1], words[2]);
                return true;
            case "/mall_password":
                p.SendText(Texts.MallNotAvailable);
                return true;
            case "/mall_close":
                return true;
            default:
                return false;
        }
    }
}
