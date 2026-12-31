using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

/// <summary>A building of a guild's plot (docs/design/guilds/guild-land.md): it is seen as an NPC is, and nothing hits it</summary>
internal sealed class BuildingEntity : Entity
{
    private readonly int _turnX, _turnY;

    public BuildingEntity(IAnimationManager animations, uint vid, uint number, int turnX, int turnY) : base(animations, vid)
    {
        EntityClass = number;
        (_turnX, _turnY) = (turnX, turnY);
    }

    public override EEntityType Type => EEntityType.BUILDING;

    public override byte HealthPercentage => 100;

    /// <summary>
    /// GC 1 with the building's number as race and its angle; the two other turns go in the two words of the affect flags, x then y
    /// (no public source). No additional-information packet.
    /// </summary>
    internal static SpawnCharacter Seen(uint vid, uint number, int x, int y, float angle, int turnX, int turnY) => new()
    {
        Vid = vid, CharacterType = EEntityType.BUILDING, Class = (ushort)number, Angle = angle, PositionX = x, PositionY = y,
        Affects = (uint)turnX | ((ulong)(uint)turnY << 32)
    };

    public override void ShowEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.Send(Seen(Vid, EntityClass, PositionX, PositionY, Rotation, _turnX, _turnY));
    }

    public override void HideEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.Send(new RemoveCharacter { Vid = Vid });
    }

    protected override void OnNewNearbyEntity(IEntity entity)
    {
    }

    protected override void OnRemoveNearbyEntity(IEntity entity)
    {
    }

    public override void OnDespawn()
    {
    }

    public override int Damage(IEntity? attacker, EDamageType damageType, int damage) => 0;

    public override uint GetPoint(EPoint point) => 0;

    public override EBattleType GetBattleType() => EBattleType.MELEE;

    public override int GetMinDamage() => 0;

    public override int GetMaxDamage() => 0;

    public override int GetBonusDamage() => 0;

    public override void AddPoint(EPoint point, int value)
    {
    }

    public override void SetPoint(EPoint point, uint value)
    {
    }
}
