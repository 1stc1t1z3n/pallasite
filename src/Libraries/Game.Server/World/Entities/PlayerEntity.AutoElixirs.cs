using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    private ServerTimestamp? _lifeElixirAt, _spElixirAt, _elixirSavedAt, _elixirCheckedAt;
    private bool _elixirUnsaved;

    // the elixirs whose rows the client of this session has
    private ItemInstance? _lifeRow, _spRow;

    /// <summary>A use of an elixir: off if on; on otherwise, one split off a pile, and another of its kind goes off and keeps what it has left</summary>
    internal async Task ToggleElixirAsync(ItemInstance elixir, int charge)
    {
        if (AutoElixirs.IsOn(elixir))
        {
            SwitchElixir(elixir, on: false);
            ShowElixirRows();
            this.SendText(Texts.Items.ElixirOff);
            return;
        }

        if (charge <= 0)
        {
            this.SendText(Texts.Items.NoEffectYet); // a row of the item table with no charge: kept
            return;
        }

        if (elixir.Count > 1)
        {
            if (await SplitOneOffAsync(elixir) is not { } one)
            {
                this.SendText(Texts.Items.ElixirNoRoom);
                return;
            }

            elixir = one;
        }

        var life = AutoElixirs.GivesLife(elixir.ItemId) == true;
        SwitchOffElixirs(life);
        elixir.Sockets[AutoElixirs.TOTAL] = charge;
        SwitchElixir(elixir, on: true);
        if (life) _lifeElixirAt = null; // the first drink comes at once
        else _spElixirAt = null;
        ShowElixirRows();
        this.SendText(Texts.Items.ElixirOn);
    }

    /// <summary>Switches off the elixirs that are on: of one kind, or all</summary>
    private void SwitchOffElixirs(bool? life = null)
    {
        var items = Bag.ItemList;
        for (var i = 0; i < items.Count; i++)
        {
            if (AutoElixirs.IsOn(items[i]) && (life is null || AutoElixirs.GivesLife(items[i].ItemId) == life)) SwitchElixir(items[i], on: false);
        }
    }

    private void SwitchElixir(ItemInstance elixir, bool on)
    {
        elixir.Sockets[AutoElixirs.ON] = on ? 1 : 0;
        this.SendItem(elixir);
        using var move = MoveScope.BeginNow(MoveReason.Used);
        SaveElixir(elixir);
    }

    private void SaveElixir(ItemInstance elixir)
    {
        QueueItem(elixir);
        _ = ForgetCachedItemAsync(elixir);
    }

    /// <summary>Queues the rows of the elixirs that are on: what was drunk since the last save (no I/O)</summary>
    private void SaveElixirs()
    {
        if (!_elixirUnsaved) return;
        _elixirUnsaved = false;
        using var move = MoveScope.BeginNow(MoveReason.Used);
        var items = Bag.ItemList;
        for (var i = 0; i < items.Count; i++)
        {
            if (AutoElixirs.IsOn(items[i])) SaveElixir(items[i]);
        }
    }

    /// <summary>The status rows follow the elixirs that are on: a row goes, comes, or stays</summary>
    private void ShowElixirRows()
    {
        ItemInstance? life = null, sp = null;
        var items = Bag.ItemList;
        for (var i = 0; i < items.Count; i++)
        {
            if (!AutoElixirs.IsOn(items[i])) continue;
            if (AutoElixirs.GivesLife(items[i].ItemId) == true) life = items[i];
            else sp = items[i];
        }

        ShowElixirRow(ref _lifeRow, life, AutoElixirs.LIFE_AFFECT, EApplyType.MAX_HP_PCT);
        ShowElixirRow(ref _spRow, sp, AutoElixirs.SP_AFFECT, EApplyType.MAX_SP_PCT);
    }

    // the row is not one of the affects of the character: it is told from the item, so it is never saved, dispelled or lost at a death
    private void ShowElixirRow(ref ItemInstance? shown, ItemInstance? on, uint type, EApplyType largest)
    {
        if (ReferenceEquals(shown, on)) return;
        var changesMaximum = false;
        if (shown is { } old)
        {
            var more = AutoElixirs.IsLargest(old.ItemId);
            Connection.Send(new AffectRemove { Type = type, ApplyOn = more ? ItemEffects.PointOf(largest) : (byte)0 });
            changesMaximum = more;
        }

        shown = on;
        if (on is not null)
        {
            var more = AutoElixirs.IsLargest(on.ItemId);
            Connection.Send(new AffectAdd
            {
                Type = type, PointApplyOn = more ? ItemEffects.PointOf(largest) : (byte)0, ApplyValue = more ? 1 : 0,
                Flag = (uint)on.Id.GetHashCode(), // the row's own mark of which item it is
                Duration = AutoElixirs.ROW_SECONDS, SpCost = 0,
            });
            changesMaximum |= more;
        }

        if (!changesMaximum) return;
        _maxDirty = true;
        AffectChanged(largest);
    }

    /// <summary>The 1 % of the largest size that is on</summary>
    private int ElixirBonus(EApplyType apply) =>
        apply == EApplyType.MAX_HP_PCT && _lifeRow is { } life && AutoElixirs.IsLargest(life.ItemId) ||
        apply == EApplyType.MAX_SP_PCT && _spRow is { } sp && AutoElixirs.IsLargest(sp.ItemId)
            ? 1
            : 0;

    /// <summary>
    /// The elixirs that are on pour what is missing into the flow of the ordinary potions: each kind once a second, one of them a step at most.
    /// No allocation while nothing is missing, and no write for each drink (<see cref="SaveElixirs"/> every ten seconds)
    /// </summary>
    private void DrinkElixirs(TickContext ctx)
    {
        if (_elixirUnsaved && (_elixirSavedAt is not { } saved || ctx.ElapsedSince(saved) >= TimeSpan.FromSeconds(10)))
        {
            _elixirSavedAt = ctx.Timestamp;
            SaveElixirs();
        }

        if (_deadLettered) return;
        if (_elixirCheckedAt is not { } checkedAt || ctx.ElapsedSince(checkedAt) >= TimeSpan.FromSeconds(1))
        {
            _elixirCheckedAt = ctx.Timestamp;
            if (InRound && (_lifeRow ?? _spRow) is not null)
            {
                SwitchOffElixirs(); // nothing is drunk in a match
                this.SendText(Texts.Items.ElixirOffInMatch);
            }

            ShowElixirRows(); // after a login too
        }

        if (_lifeRow is null && _spRow is null || Dead || IsDisabled || InRound || InQuiz) return;
        // one drink a step: the Moon waits for a step the Sun does not take
        if (!DrinkElixir(ctx, _lifeRow, life: true)) DrinkElixir(ctx, _spRow, life: false);
    }

    /// <summary>One drink of the elixir a row shows, when its second is due and something is missing; false when it took none</summary>
    private bool DrinkElixir(TickContext ctx, ItemInstance? item, bool life)
    {
        var last = life ? _lifeElixirAt : _spElixirAt;
        if (item is null || last is { } at && ctx.ElapsedSince(at) < TimeSpan.FromSeconds(1)) return false;

        // still the elixir that is on in his bag: the row follows only once a second
        if (!AutoElixirs.IsOn(item) || item.PlayerId != Player.Id || item.Window != WindowType.INVENTORY ||
            !ReferenceEquals(Bag.GetItem((ushort)item.Position), item) || IsExpired(item) || Bag.IsBusy(item))
        {
            return false;
        }

        var missing = life // less what is still flowing in
            ? (long)GetPoint(EPoint.MAX_HP) - Health - HpRecovery
            : (long)GetPoint(EPoint.MAX_SP) - Mana - SpRecovery;
        if (missing <= 0) return false;

        var total = _itemManager.GetItem(item.ItemId)?.Values.ElementAtOrDefault(0) ?? 0;
        if (total <= 0)
        {
            SwitchElixir(item, on: false); // no charge to drink from: kept
            ShowElixirRows();
            return false;
        }

        var used = Math.Clamp(item.Sockets[AutoElixirs.USED], 0, total);
        var given = Math.Min(missing, total - used);
        SendSpecialEffect(life ? ESpecialEffect.AUTO_HP_RESTORED : ESpecialEffect.AUTO_SP_RESTORED); // each drink, to all in sight
        if (life)
        {
            _lifeElixirAt = ctx.Timestamp;
            AddRecovery(given, 0);
        }
        else
        {
            _spElixirAt = ctx.Timestamp;
            AddRecovery(0, given);
        }

        item.Sockets[AutoElixirs.USED] = used + (int)given;
        if (used + given < total)
        {
            _elixirUnsaved = true;
            this.SendItem(item);
            return true;
        }

        item.Sockets[AutoElixirs.ON] = 0;
        using (MoveScope.BeginNow(MoveReason.Used)) TakeFrom(item, 1); // empty: it goes
        ShowElixirRows();
        return true;
    }
}
