using Pallasite.API.Core.Models;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The keys and the objects of a phase (docs/design/dungeons/dungeon-pieces.md, P2). A key is a cell of a bag in memory and never a row. The keys of a phase end
/// with it: on the ground and in the bags.
/// </summary>
internal sealed partial class DungeonRun : IKeyKeeper
{
    /// <summary>At most so many keys lie on one copy by falling: the next one waits for room</summary>
    internal const int MostKeysOnGround = 20;

    private readonly List<(MonsterEntity Npc, uint Vnum)> _objects = [];
    private readonly List<GroundItem> _keysDown = [];
    /// <summary>The keys that fell or were dropped and may still lie there</summary>
    internal IReadOnlyList<GroundItem> KeysDown => _keysDown;

    private int[] _keyKills = [], _keyNeed = [], _keyToOpen = []; // by the index of the key of the phase
    private int _closed, _toClose;
    private bool _used;

    private DungeonPhase? Fighting => Now == Stage.Fighting && !_lost && !Copy.Closing ? File.PhaseList[Phase] : null;

    /// <summary>Whether this character may still hold a key of this copy: inside it, in the phase that runs. Dead or in a form, he keeps them</summary>
    public bool Holds(PlayerEntity player) =>
        Fighting is not null && player.SpawnedOn == Copy && player.WarpTo is null && !player.IsGone;

    /// <summary>Whether he may do something with one now</summary>
    private bool Open(PlayerEntity player) => Holds(player) && !player.Dead;

#pragma warning disable CA5394 // game draws, not secrets
    private int Draw(int[] between) => dice.Next(between[0], between[1] + 1);
#pragma warning restore CA5394

    private void BeginKeys(DungeonPhase phase)
    {
        EndKeys();
        (_used, _closed, _toClose) = (false, 0, 0);
        var keys = phase.Keys ?? [];
        _keyKills = new int[keys.Count];
        _keyNeed = new int[keys.Count];
        _keyToOpen = new int[keys.Count];
        for (var k = 0; k < keys.Count; k++)
        {
            _keyNeed[k] = Draw(keys[k].EveryKills!);
            if (keys[k].EveryOpened is { } opened) _keyToOpen[k] = Draw(opened);
        }

        foreach (var o in phase.Objects ?? [])
        {
            if (Copy.SpawnMonster(o.Npc, o.X, o.Y) is not { } put)
            {
                Broken = $"the object {o.Npc} of a phase could not be put";
                continue;
            }

            _objects.Add((put, o.Npc));
            if (phase.Until.Used is { } used && used.On == o.Npc) _toClose++;
        }
    }

    /// <summary>The kill of a monster of <c>from</c>, by whoever and whatever it carries: it counts, and at the number drawn a key falls</summary>
    private void CountForKeys(MonsterEntity monster)
    {
        if (monster.NoKill || Fighting is not { Keys: { } keys }) return; // a revived one counts for nothing
        for (var k = 0; k < keys.Count; k++)
        {
            if (Array.IndexOf(keys[k].From!, monster.Proto.Id) < 0 || ++_keyKills[k] < _keyNeed[k]) continue;
            _keysDown.RemoveAll(static g => g.Gone);
            if (_keysDown.Count >= MostKeysOnGround) continue; // due: it falls at the next kill that finds room
            (_keyKills[k], _keyNeed[k]) = (0, Draw(keys[k].EveryKills!));
            Lay(new ItemInstance { ItemId = keys[k].Item, Count = 1, IsKey = true }, monster.PositionX, monster.PositionY);
        }
    }

    public void Lay(ItemInstance key, int x, int y)
    {
        // the one thing the phase ends by never goes from the ground: from a boss that does not come back it falls only once (one that does drops another)
        var keeps = Now == Stage.Fighting && File.PhaseList[Phase].EndsByTheOne(key.ItemId);
        var down = Copy.Lay(key, x, y, lifetime: keeps ? TimeSpan.FromSeconds(File.TimeLimitSeconds) : null);
        down.KeyOf = this;
        _keysDown.Add(down);
    }

    public void PickKey(PlayerEntity player, GroundItem down)
    {
        if (!Open(player) || down.Map != Copy) return;
        var key = down.Item;
        if (player.KeysOf(key.ItemId) >= Fighting!.MostInBag)
        {
            player.SendText(Texts.Dungeons.KeyEnough);
            return;
        }

        // with a move of the bag under way its undo goes back to the old cell: a key must not be in it by then (try again)
        if (player.Bag.AnyBusy)
        {
            player.SayWhy(Texts.Refusal.Pending);
            return;
        }

        if (!down.TryClaim()) return;
        if (!player.TakeKey(key, this))
        {
            down.ReleaseClaim();
            player.SendText(Texts.Items.InventoryFull);
            return;
        }

        _keysDown.Remove(down);
        player.TellPickedUp(key);
        Copy.DespawnEntity(down);
    }

    /// <summary>Dropped by hand: for another member to pick up</summary>
    public void DropKey(PlayerEntity player, ItemInstance key)
    {
        if (!Open(player)) return;
        player.RemoveKey(key);
        Lay(key, player.PositionX, player.PositionY);
    }

    /// <summary>Dragged onto an object (the caller saw that it is within reach)</summary>
    public void GiveKey(PlayerEntity player, MonsterEntity target, ItemInstance key)
    {
        if (!Open(player)) return;
        var n = _objects.FindIndex(o => o.Npc == target);
        if (n < 0) return;
        var phase = Fighting!;
        if (phase.Keys!.Any(k => k.False && k.Item == key.ItemId))
        {
            player.RemoveKey(key);
            player.SendText(Texts.Dungeons.FalseKey);
            return;
        }

        if (phase.Until.Used is not { } used || used.Item != key.ItemId || used.On != _objects[n].Vnum)
        {
            player.SendText(Texts.Dungeons.OtherKey);
            return;
        }

        player.RemoveKey(key);
        _objects.RemoveAt(n);
        world.DespawnEntity(target);
        if (world.PlaceOf(player.Player.Id) is { } place) place.Casts++; // taking part: a seal is as a cast on a member
        Tell(Texts.Dungeons.SealsClosed, ++_closed, _toClose);
        if (_closed == _toClose) _used = true;
    }

    /// <summary>Used with a right click: a chest opens (the drawn one has the next item in it), or the item that ends the phase is used</summary>
    public void UseKey(PlayerEntity player, ItemInstance key)
    {
        if (!Open(player)) return;
        var phase = Fighting!;
        var keys = phase.Keys!;
        for (var k = 0; k < keys.Count; k++)
        {
            if (keys[k].Item != key.ItemId || keys[k].OpensInto == 0) continue;
            if (--_keyToOpen[k] > 0)
            {
                player.RemoveKey(key);
                player.SendText(Texts.Dungeons.Empty);
                return;
            }

            _keyToOpen[k] = Draw(keys[k].EveryOpened!);
            key.ItemId = keys[k].OpensInto;
            player.SendItem(key);
            return;
        }

        if (phase.Until.Used is { On: 0 } used && used.Item == key.ItemId)
        {
            player.RemoveKey(key);
            _used = true;
        }
    }

    /// <summary>The objects and every key of the copy, on the ground and in the bags, end</summary>
    private void EndKeys()
    {
        foreach (var (npc, _) in _objects) world.DespawnEntity(npc);
        _objects.Clear();
        foreach (var down in _keysDown)
        {
            if (!down.Gone && down.TryClaim()) Copy.DespawnEntity(down);
        }

        _keysDown.Clear();
        for (var i = world.KeyHolders.Count - 1; i >= 0; i--) world.KeyHolders[i].EndKeys(this);
    }
}
