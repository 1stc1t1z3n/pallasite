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
internal sealed class StorageWindow(IItemManager items, TimeProvider time, ILogger logger, StorageOptions options)
{
    /// <summary>
    /// How far from the NPC the window works; checked on every action. The client closes its own window at 1000: the rest
    /// is a margin for the lag of a player who walks away just as he acts.
    /// </summary>
    internal const int MAX_DISTANCE = 1100;

    internal const int Columns = 5, RowsPerPage = 9, MaxPages = 3;
    internal const int MaxWrongTries = 5;
    internal static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    /// <summary>The lock of the account in the shared cache lives this long and is renewed while the window is open</summary>
    internal static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(60);

    internal static readonly TimeSpan HoldRenewEvery = TimeSpan.FromSeconds(20);

    internal static string HoldKey(Guid account) => "storage:lock:" + account.ToString("N");


    private enum State { Closed, Asking, Open }

    private State _state;
    private IEntity? _npc;
    private Guid _account;
    private StorageSettingsData _settings = StorageSettingsData.Default;
    private ItemInstance?[] _cells = [];
    private int _epoch;
    private bool _busy;
    private long? _openedAt; // when the last opening began: two openings need <see cref="StorageOptions.ReopenSeconds"/> between them
    private string? _hold; // the token of this window in the lock of the account, once it holds it

    public bool IsOpen => _state == State.Open;

    /// <summary>Asking for the password or open: no trade, shop or window of an NPC meanwhile</summary>
    public bool IsActive => _state != State.Closed;

    /// <summary>
    /// The box only asked for the password: that is a question, not a window. Starting anything else ends it, as an empty answer does
    /// </summary>
    internal void EndQuestion(PlayerEntity player)
    {
        if (_state == State.Asking) Close(player);
    }

    internal int Rows => _cells.Length / Columns;

    // ---- opening and closing

    public void Open(PlayerEntity player, IEntity npc)
    {
        if (player.Connection.AccountId is not { } account || player.WriteBehind is null ||
            player.StorageRepository is null || player.SharedCache is null)
        {
            player.SendText(Texts.Storage.NotAvailable);
            return;
        }

        if (!CanStart(player) || !Near(player, npc))
        {
            player.SendText(Texts.Storage.NotNow);
            return;
        }

        if (IsOpen) return;
        if (player.RefuseInQuiz()) return;
        if (_state == State.Asking)
        {
            if (_hold is not null) player.SendChatCommand("ShowMeSafeboxPassword"); // asked again: the same prompt
            return;
        }

        var wait = TimeSpan.FromSeconds(options.ReopenSeconds);
        if (_openedAt is { } before && time.GetElapsedTime(before) is var since && since < wait)
        {
            player.SendText(Texts.Storage.TooSoon, (int)Math.Ceiling((wait - since).TotalSeconds));
            return;
        }

        _openedAt = time.GetTimestamp();
        (_state, _npc, _account) = (State.Asking, npc, account);
        _epoch++;
        _cells = [];
        _ = HoldAsync(player, _epoch);
    }

    /// <summary>
    /// Takes the lock of the account in the shared cache (one open storage per account across every core), and only then asks
    /// for the password. The lock is the window's own token and expires if nobody renews it.
    /// </summary>
    private async Task HoldAsync(PlayerEntity p, int epoch)
    {
        var token = Guid.NewGuid().ToString("N");
        var account = _account;
        var cache = p.SharedCache!;
        var got = false;
        try
        {
            got = await cache.SetIfAbsentAsync(HoldKey(account), token, HoldTime);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The lock of a storage could not be taken");
        }

        if (epoch != _epoch)
        {
            if (got) await ReleaseAsync(cache, account, token); // closed meanwhile: nobody holds it any more
            return;
        }

        if (!got)
        {
            p.SendText(Texts.Storage.OpenElsewhere);
            Close(p, notify: false);
            return;
        }

        _hold = token;
        _ = RenewAsync(p, epoch, token);
        p.SendChatCommand("ShowMeSafeboxPassword");
    }

    /// <summary>Renews the lock while the window is asking or open; a lock that is gone (expired, taken) closes the window</summary>
    private async Task RenewAsync(PlayerEntity p, int epoch, string token)
    {
        var (cache, account) = (p.SharedCache!, _account);
        // ponytail: after a close the sleeping loop wakes once more (at most 20 s) and ends on the epoch
        while (true)
        {
            {
                await Task.Delay(HoldRenewEvery, time);
                if (epoch != _epoch) return;
                long renewed;
                try
                {
                    renewed = await cache.ExpireIfEqualsAsync(HoldKey(account), token, HoldTime);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "The lock of a storage could not be renewed");
                    continue; // the cache may be back before the lock runs out
                }

                if (epoch != _epoch) return;
                if (renewed == 0)
                {
                    p.SendText(Texts.Storage.OpenElsewhere);
                    Close(p);
                    return;
                }
            }
        }
    }

    private async Task ReleaseAsync(IRedisStore cache, Guid account, string token)
    {
        try
        {
            await cache.DelIfEqualsAsync(HoldKey(account), token); // only the owner's token deletes it
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The lock of a storage was not released: it expires by itself");
        }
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
        if (_hold is { } token && player.SharedCache is { } cache)
        {
            _ = ReleaseAsync(cache, _account, token);
        }

        _hold = null;
        if (notify) player.SendChatCommand("CloseSafebox");
    }

    /// <summary>The shared list of "why not now" (the storage's own window and its NPC's dialog do not count); the module keeps its own text</summary>
    private static bool CanStart(PlayerEntity p) => p.WhyNot(Activity.Storage) is null;

    private static bool Near(PlayerEntity player, IEntity npc) =>
        npc.Map == player.Map && player.DistanceTo(npc) <= MAX_DISTANCE;

    /// <summary>Open, nothing in flight, and everything a storage action needs still true now</summary>
    private bool Ready(PlayerEntity p) =>
        IsOpen && !_busy && _npc is { } npc && Near(p, npc) && p.CanReceiveReward && p.Trade is null &&
        p.Shop is null && p.PendingTrades == 0 && p.OwnShop is null && p.Visiting is null;

    // ---- password

    private bool _checking;

    /// <summary>The chat line <c>/safebox_password</c>: the client's answer to <c>ShowMeSafeboxPassword</c></summary>
    public async Task PasswordAsync(PlayerEntity p, string password)
    {
        if (_state != State.Asking || _hold is null || _checking || _npc is not { } npc) return;
        if (!Near(p, npc) || !p.CanReceiveReward || !CanStart(p))
        {
            p.SayWhy(Near(p, npc) ? p.WhyNot(Activity.Storage)?.Text : Texts.Refusal.TooFar);
            Close(p);
            return;
        }

        _checking = true;
        var epoch = _epoch;
        try
        {
            StorageSettingsData settings;
            try
            {
                // the settings only: a locked account or a wrong password never reads the items
                settings = await p.StorageRepository!.GetSettingsAsync(_account);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Reading the storage of an account failed");
                if (epoch == _epoch)
                {
                    p.SendText(Texts.Storage.Failed);
                    Close(p);
                }

                return;
            }

            if (epoch != _epoch) return;
            // a storage that holds items is in use (it was before the fee, and has no row when its password never changed nor failed):
            // it counts as paid, and the row says so with no charge. Only an empty one without the row pays
            IReadOnlyList<ItemInstance>? held = null;
            var inUse = false;
            var free = options.OpenFee == 0; // no fee: nothing to pay, nothing to write
            if (!settings.Paid && !free)
            {
                held = await ReadItemsAsync(p, epoch);
                if (held is null) return;
                if (epoch != _epoch) return;
                inUse = held.Count > 0;
                if (!inUse && p.Player.Gold < options.OpenFee)
                {
                    p.SendText(Texts.Storage.NeedsFee, options.OpenFee); // nothing is paid, nothing is counted: the storage never opened
                    _openedAt = null; // and its 10 seconds do not start
                    Close(p);
                    return;
                }
            }

            var now = time.GetUtcNow().UtcDateTime;
            if (settings.LockedUntil is { } until && until > now)
            {
                p.Connection.Send(new SafeboxWrongPassword());
                p.SendText(Texts.Storage.Locked, Math.Max(1, (int)Math.Ceiling((until - now).TotalMinutes)));
                Close(p);
                return;
            }

            var ok = StoragePassword.IsValid(password) && await StoragePassword.VerifyAsync(settings.PasswordHash, password);
            if (epoch != _epoch) return;
            if (!ok)
            {
                await WrongAsync(p, epoch);
                return;
            }

            if (settings.FailedTries != 0 || settings.LockedUntil is not null || inUse)
            {
                settings = settings with { FailedTries = 0, LockedUntil = null, Paid = settings.Paid || inUse };
                if (!await SaveSettingsAsync(p, settings, epoch)) return;
            }

            if (!settings.Paid && !free)
            {
                if (!await PayAsync(p, settings, epoch)) return;
                settings = settings with { Paid = true };
            }

            var items = held ?? await ReadItemsAsync(p, epoch);
            if (items is null) return;
            if (epoch != _epoch) return;
            if (p.WhyNot(Activity.Storage) is { } why) // the reads took time: a market request or a yang unit may have begun
            {
                p.SayWhy(why.Text);
                Close(p);
                return;
            }

            _settings = settings;
            Load(items);
            _state = State.Open;
            SendAll(p);
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>
    /// A wrong password: counted in the database with one atomic update (a restart does not forget it, and two cores
    /// never overwrite each other's count), the window stays closed. An empty line is not a try (see HandleLineAsync).
    /// </summary>
    private async Task WrongAsync(PlayerEntity p, int epoch)
    {
        var locked = false;
        var saved = true;
        try
        {
            locked = await p.WriteBehind!.CountWrongStorageTryAsync(_account, MaxWrongTries,
                time.GetUtcNow().UtcDateTime + LockTime, p.Player.Id, p.Session);
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
        {
            saved = false;
        }

        if (epoch != _epoch) return;
        p.Connection.Send(new SafeboxWrongPassword());
        if (!saved) p.SendText(Texts.Storage.Failed);
        else if (locked) p.SendText(Texts.Storage.Locked, (int)LockTime.TotalMinutes);
        Close(p);
    }

    /// <summary>The items of the storage, or null (the player is told and the window closed) when the read failed</summary>
    private async Task<IReadOnlyList<ItemInstance>?> ReadItemsAsync(PlayerEntity p, int epoch)
    {
        try
        {
            return await p.StorageRepository!.GetItemsAsync(_account);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Reading the storage of an account failed");
            if (epoch == _epoch)
            {
                p.SendText(Texts.Storage.Failed);
                Close(p);
            }

            return null;
        }
    }

    /// <summary>
    /// The fee of the first opening: the yang and the row of the storage (paid) in one write unit, so the fee is taken once and only
    /// with the row; a refused unit gives the yang back and the storage stays closed. No await between the check and the charge.
    /// </summary>
    private async Task<bool> PayAsync(PlayerEntity p, StorageSettingsData settings, int epoch)
    {
        var fee = options.OpenFee;
        if (p.Player.Gold < fee || p.YangBusy || p.WhyNot(Activity.Storage) is not null)
        {
            p.SendText(Texts.Storage.NeedsFee, fee);
            _openedAt = null; // the opening did not go through: its 10 seconds do not start (a wrong password still counts as an opening)
            Close(p);
            return false;
        }

        var committing = false;
        using var move = MoveScope.Begin(MoveReason.StorageFee);
        using var unit = p.BeginCommitUnit();
        p.AddPoint(EPoint.GOLD, -(int)fee);
        try
        {
            _ = p.WriteBehind!.SaveStorageSettingsCommittedAsync(_account, settings with { Paid = true }, p.Player.Id, p.Session);
            committing = true;
            await unit.CommitAsync();
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
        {
            if (p.KnownNotWritten(e, committing, "storage fee")) p.AddPoint(EPoint.GOLD, (int)fee);
            if (epoch == _epoch)
            {
                p.SendText(Texts.Storage.Failed);
                Close(p);
            }

            return false;
        }

        p.SendPointChange(EPoint.GOLD, -(long)fee); // the payment is certain: the bag shows the new yang now
        return epoch == _epoch;
    }

    private async Task<bool> SaveSettingsAsync(PlayerEntity p, StorageSettingsData settings, int epoch,
        bool closeOnFailure = true)
    {
        try
        {
            await p.WriteBehind!.SaveStorageSettingsCommittedAsync(_account, settings, p.Player.Id, p.Session);
            return true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
        {
            if (closeOnFailure && epoch == _epoch)
            {
                p.SendText(Texts.Storage.Failed);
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
            p.SendText(Texts.Storage.BadPassword, StoragePassword.MaxLength);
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
                _busy = false;
                await WrongAsync(p, epoch);
                return;
            }

            var hash = await StoragePassword.HashAsync(newPassword);
            if (epoch != _epoch) return;
            var next = _settings with { PasswordHash = hash, FailedTries = 0, LockedUntil = null };
            if (!await SaveSettingsAsync(p, next, epoch)) return;
            if (epoch != _epoch) return;
            _settings = next;
            p.SendText(Texts.Storage.PasswordChanged);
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
            Count = item.Count, Flags = proto?.Flags ?? 0, AntiFlags = item.AntiFlagsOnTheWire(proto),
        };
        item.Sockets.AsSpan(0, ItemInstance.SOCKET_COUNT).CopyTo(packet.Sockets);
        for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
        {
            packet.Bonuses[i].BonusId = item.Attributes[i].Type;
            packet.Bonuses[i].Value = item.Attributes[i].Value;
        }

        p.Connection.Send(packet);
    }

    // ---- how a write unit ended

    private enum Outcome { Done, Failed, Conflict, Unknown }

    /// <summary>
    /// Says how the commit of a unit ended. The caller starts the commit itself (<c>OutcomeOfAsync(unit.CommitAsync())</c>):
    /// ending the unit inside an async helper would leave it open for the caller, and its disposal would queue it again.
    /// Whatever can fail in memory is done before the unit is opened: a unit that
    /// is disposed without its commit still queues the rows it holds.
    /// </summary>
#pragma warning disable VSTHRD003 // the caller started it, in its own context: see above
    private static async Task<Outcome> OutcomeOfAsync(Task commit)
    {
        try
        {
            await commit;
            return Outcome.Done;
        }
        catch (StorageConflictException)
        {
            return Outcome.Conflict;
        }
        catch (WriteOutcomeUnknownException)
        {
            return Outcome.Unknown;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            return Outcome.Failed;
        }
    }
#pragma warning restore VSTHRD003

    /// <summary>
    /// Tells the player a unit did not go through. A conflict (another core changed the rows) and an outcome that is not
    /// known both close the window: it is opened again from the database, which is the truth.
    /// </summary>
    private void Report(PlayerEntity p, Outcome outcome, int epoch, string? endsSession = null)
    {
        switch (outcome)
        {
            case Outcome.Failed:
                p.SendText(Texts.Storage.Failed);
                break;
            case Outcome.Conflict:
                logger.LogWarning("A storage move was refused: the rows were not as they were read");
                p.SendText(Texts.Storage.Conflict);
                if (epoch == _epoch) Close(p);
                break;
            case Outcome.Unknown:
                logger.LogError("A storage move may or may not have been written: the window is closed");
                p.SendText(Texts.Storage.Failed);
                // the bag in memory may say the opposite of the database: nothing is put back and the session ends (KnownNotWritten)
                if (endsSession is not null) p.KnownNotWritten(new WriteOutcomeUnknownException(endsSession), true, endsSession);
                if (epoch == _epoch) Close(p);
                break;
        }
    }

    /// <summary>
    /// What sits at the two cells above each of the cells, as memory has it: the top of a tall item that covers one of them would be
    /// there, and the database must still say the same (an empty id: nothing).
    /// </summary>
    private StoredRow[] Around(uint[] cells)
    {
        var rows = new Dictionary<uint, StoredRow>();
        foreach (var cell in cells)
        {
            for (var k = 1; k <= 2; k++)
            {
                var at = (long)cell - k * Columns;
                if (at < 0 || at >= _cells.Length || cells.Contains((uint)at)) continue;
                rows[(uint)at] = _cells[at] is { } above && above.Position == at
                    ? new StoredRow(above.Id, (uint)at, above.Count)
                    : new StoredRow(Guid.Empty, (uint)at, 0);
            }
        }

        return [.. rows.Values];
    }

    private static uint[] CellsOf(uint cell, int size)
    {
        var cells = new uint[size];
        for (var i = 0; i < size; i++) cells[i] = cell + (uint)(i * Columns);
        return cells;
    }

    /// <summary>The rows of an item can be queued without an exception (checked before a unit is opened)</summary>
    private static bool Storable(ItemInstance item) =>
        item.Id != Guid.Empty && item.Sockets is { Length: ItemInstance.SOCKET_COUNT } &&
        item.Attributes is { Length: ItemInstance.ATTRIBUTE_COUNT };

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
        if ((proto.AntiFlags & WayOut.Storage) != 0 || item.Bound)
        {
            p.SendText(Texts.Storage.CannotStore);
            return;
        }

        var slot = packet.StoragePosition;
        if (!Storable(item)) return;
        if (!Fits(slot, SizeOf(proto), null)) // out of the size, or taken
        {
            p.SayWhy(Texts.Items.NoRoomThere);
            return;
        }

        _busy = true;
        var epoch = _epoch;
        var (bagRow, cells) = (new StoredRow(item.Id, item.Position, item.Count), CellsOf(slot, SizeOf(proto)));
        p.Bag.Mark(item);
        var outcome = Outcome.Failed;
        try
        {
            using var move = MoveScope.Begin(MoveReason.StorageDeposit);
            using var unit = p.BeginCommitUnit();
            p.WriteBehind!.ExpectStorage(_account, p.Player.Id, [], [bagRow], cells, p.Session, Around(cells));
            p.QueueItemDelete(item);
            p.WriteBehind.SaveStorageItem(_account, item, slot, p.Player.Id, p.Session);
            outcome = await OutcomeOfAsync(unit.CommitAsync());
        }
        finally
        {
            p.Bag.Unmark(item);
            _busy = false;
        }

        if (outcome != Outcome.Done)
        {
            Report(p, outcome, epoch, "storage check-in");
            return;
        }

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
            position >= p.Inventory.Size || !Storable(item))
        {
            return;
        }

        if (!p.IsSpaceAvailable(item, WindowType.INVENTORY, packet.Position))
        {
            p.SayWhy(Texts.Items.NoRoomThere);
            return;
        }

        var slot = item.Position;
        var storedRow = new StoredRow(item.Id, slot, item.Count);
        (item.PlayerId, item.Window, item.Position) = (p.Player.Id, WindowType.INVENTORY, position);
        if (!p.Bag.PutBack(item) || item.Position != position)
        {
            if (item.Position != position) p.Inventory.RemoveItem(item); // took another cell: the cell asked for was not free
            (item.PlayerId, item.Position) = (0, slot);
            p.SendText(Texts.Storage.BagFull);
            return;
        }

        _busy = true;
        var epoch = _epoch;
        p.Bag.Mark(item);
        var outcome = Outcome.Failed;
        try
        {
            using var move = MoveScope.Begin(MoveReason.StorageWithdraw);
            using var unit = p.BeginCommitUnit();
            p.WriteBehind!.ExpectStorage(_account, p.Player.Id, [storedRow], [], [], p.Session);
            p.WriteBehind.DeleteStorageItem(_account, item.Id, p.Player.Id, p.Session);
            p.QueueItem(item);
            outcome = await OutcomeOfAsync(unit.CommitAsync());
        }
        finally
        {
            p.Bag.Unmark(item);
            _busy = false;
        }

        if (outcome != Outcome.Done)
        {
            if (outcome is Outcome.Failed or Outcome.Conflict)
            {
                p.Inventory.RemoveItem(item); // nothing was written: the item stays in the storage
                (item.PlayerId, item.Position) = (0, slot);
            }

            // an unknown outcome leaves the bag as it is: giving the item back could make it twice
            Report(p, outcome, epoch, "storage check-out");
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
            packet.ToPosition >= _cells.Length || items.GetItem(item.ItemId) is not { } proto || !Storable(item))
        {
            return;
        }

        var count = packet.Count == 0 ? item.Count : packet.Count;
        if (count > item.Count) return;

        var from = item.Position;
        var to = (uint)packet.ToPosition;
        var other = _cells[to];
        var stackable = p.Bag.CanStack(item);
        var saves = new List<(ItemInstance Item, uint Cell)>();
        var deletes = new List<ItemInstance>();
        var expectRows = new List<StoredRow> { new(item.Id, from, item.Count) };
        uint[] freeCells = [];
        var reason = MoveReason.Unspecified; // a move inside the storage that only changes a cell writes no line
        ItemInstance? created = null;
        byte mergedInto = 0, mergedFrom = 0; // new counts, when stacks merge
        if (other is not null)
        {
            // only a stack onto the same stack
            if (other.Position != to || !p.Bag.CanJoin(item, other) || !Storable(other))
            {
                return;
            }

            var room = Inventory.MaxStack - (int)other.Count; // in int: a stack of 201 to 255 has no room, and nothing wraps
            if (room <= 0) return;
            var moved = Math.Min((int)count, room);
            mergedInto = (byte)(other.Count + moved);
            mergedFrom = (byte)(item.Count - moved);
            expectRows.Add(new StoredRow(other.Id, other.Position, other.Count));
            saves.Add((Clone(other, mergedInto, Guid.Empty), other.Position));
            if (mergedFrom == 0) deletes.Add(item);
            else saves.Add((Clone(item, mergedFrom, Guid.Empty), from));
            reason = MoveReason.StackMerged;
        }
        else if (count == item.Count)
        {
            if (!Fits(to, SizeOf(proto), item))
            {
                p.SayWhy(Texts.Items.NoRoomThere);
                return;
            }

            freeCells = CellsOf(to, SizeOf(proto));
            saves.Add((item, to));
        }
        else
        {
            // part of a stack to an empty cell: a new item of its own
            if (!stackable || !Fits(to, SizeOf(proto), item)) return;
            freeCells = CellsOf(to, SizeOf(proto));
            created = Clone(item, count, Guid.NewGuid());
            saves.Add((created, to));
            saves.Add((Clone(item, (byte)(item.Count - count), Guid.Empty), from));
            reason = MoveReason.StackSplit;
        }

        _busy = true;
        var epoch = _epoch;
        var outcome = Outcome.Failed;
        try
        {
            using var unit = p.BeginCommitUnit();
            p.WriteBehind!.ExpectStorage(_account, p.Player.Id, expectRows, [], freeCells, p.Session, Around(freeCells));
            foreach (var (save, cell) in saves)
            {
                // the part that was split off, and the stack that got a join, point to the stack they came from
                using var move = save == created || (other is not null && save.Id == other.Id)
                    ? MoveScope.Begin(reason, item.Id)
                    : MoveScope.Begin(reason);
                p.WriteBehind.SaveStorageItem(_account, save, cell, p.Player.Id, p.Session);
            }

            using (MoveScope.Begin(reason))
            {
                foreach (var gone in deletes) p.WriteBehind.DeleteStorageItem(_account, gone.Id, p.Player.Id, p.Session);
            }

            outcome = await OutcomeOfAsync(unit.CommitAsync());
        }
        finally
        {
            _busy = false;
        }

        if (outcome != Outcome.Done)
        {
            Report(p, outcome, epoch);
            return;
        }

        if (epoch != _epoch || !IsOpen) return;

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
                else if (_state == State.Asking) Close(p); // an empty line is a cancel, not a wrong try
                return true;
            case "/safebox_close":
                Close(p); // the client closes its window only when the server answers with its close command
                return true;
            case "/safebox_change_password":
                if (words.Length == 3) await ChangePasswordAsync(p, words[1], words[2]);
                return true;
            case "/mall_password":
                p.SendText(Texts.Storage.MallNotAvailable);
                return true;
            case "/mall_close":
                return true;
            default:
                return false;
        }
    }
}
