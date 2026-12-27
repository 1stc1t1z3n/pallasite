using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

/// <summary>
/// A kingdom's access ground in a war (docs/design/kingdom-war.md): the monsters and the boss that gives the key, the seal that takes it,
/// and whether its gate is shut, open, or the kingdom is out. All on the tick
/// </summary>
internal sealed class KingdomGround(EEmpire kingdom, Map copy, AccessGround file, KingdomWarService war, KingdomWarOptions options) : WarGroundRules(options), IKeyKeeper
{
    public EEmpire Kingdom { get; } = kingdom;

    public Map Copy { get; } = copy;

    private MonsterEntity? _boss, _seal;
    private GroundItem? _keyDown;

    /// <summary>The boss fell: the key exists from then on</summary>
    public bool BossDown { get; private set; }

    /// <summary>When the key was given to the seal, on the server's monotonic clock</summary>
    public long? OpenedAt { get; set; }

    public bool Out { get; set; }

    public bool Shut => OpenedAt is null && !Out;

    public MonsterEntity? Boss => _boss;

    public MonsterEntity? Seal => _seal;

    public IReadOnlyList<MonsterEntity> Monsters => _monsters;

    private readonly List<MonsterEntity> _monsters = [];

    /// <summary>Puts what the file has on the ground; false when something found no free ground</summary>
    public bool Fill(Map original)
    {
        if (file.Monsters is null) Copy.FillAsTheMap(original); // the map's own regen files, through the world's own spawning
        foreach (var spawn in (file.Monsters ?? []).Select(s => s!))
        {
            for (var i = 0; i < spawn.Count; i++)
            {
                if (Copy.SpawnMonster(spawn.Monster, spawn.X, spawn.Y) is not { } monster) return false;
                _monsters.Add(monster);
            }
        }

        _boss = Copy.SpawnMonster(file.Boss!.Monster, file.Boss.X, file.Boss.Y);
        _seal = Copy.SpawnMonster(file.Seal!.Npc, file.Seal.X, file.Seal.Y);
        return _boss is not null && _seal is not null;
    }

    public override void MonsterDied(MonsterEntity monster)
    {
        if (monster != _boss || BossDown) return;
        BossDown = true;
        var key = war.NewKey();
        if (monster.Slayer is PlayerEntity killer && Holds(killer) && !killer.Bag.AnyBusy && killer.TakeKey(key, this)) killer.TellPickedUp(key);
        else LayAtTheBoss(key);
    }

    /// <summary>A fall here sends him to the village: his place ends at once, so a logout or a relog does the same as the restart</summary>
    public override void PlayerDied(PlayerEntity player) => war.Fell(player);

    public bool Holds(PlayerEntity player) =>
        Shut && BossDown && !player.Dead && player.SpawnedOn == Copy && player.WarpTo is null && !player.IsGone;

    /// <summary>There is one key, and it cannot be lost: with nobody who holds it and none on the ground, it lies at the boss's place</summary>
    public void KeepTheKey(World.World world)
    {
        if (!BossDown || !Shut || _keyDown is { Gone: false }) return;
        foreach (var holder in world.KeyHolders)
        {
            if (holder.Keys!.ContainsValue(this)) return;
        }

        LayAtTheBoss(war.NewKey());
    }

    /// <summary>Wherever it was let go, it goes back to the boss's place</summary>
    public void Lay(ItemInstance key, int x, int y) => LayAtTheBoss(key);

    private void LayAtTheBoss(ItemInstance key)
    {
        if (!Shut || _keyDown is { Gone: false }) return;
        var at = DungeonManager.Corner(Copy, file.Boss!.X, file.Boss.Y);
        _keyDown = Copy.Lay(key, at.X, at.Y);
        _keyDown.KeyOf = this;
    }

    public void PickKey(PlayerEntity player, GroundItem down)
    {
        if (!Holds(player) || down.Map != Copy || player.Bag.AnyBusy || !down.TryClaim()) return;
        if (!player.TakeKey(down.Item, this))
        {
            down.ReleaseClaim();
            player.SendText(Texts.Items.InventoryFull);
            return;
        }

        player.TellPickedUp(down.Item);
        Copy.DespawnEntity(down);
    }

    public void DropKey(PlayerEntity player, ItemInstance key)
    {
        if (!Holds(player)) return;
        player.RemoveKey(key);
        LayAtTheBoss(key);
    }

    public void GiveKey(PlayerEntity player, MonsterEntity target, ItemInstance key)
    {
        if (!Holds(player) || target != _seal) return;
        player.RemoveKey(key);
        war.OpenGate(this);
    }

    public void UseKey(PlayerEntity player, ItemInstance key)
    {
    }
}
