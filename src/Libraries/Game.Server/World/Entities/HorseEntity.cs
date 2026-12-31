using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The horse a player called with his seal (docs/design/characters/horse.md): a creature of type HORSE that follows its owner and cannot be hit,
/// targeted, pushed or blocked. It costs nothing while the owner stands: <see cref="Follow"/> runs on his tick and
/// walks it only when he is a few metres away (never for a horse that is close).
/// </summary>
public sealed class HorseEntity : Entity
{
    /// <summary>The horse walks to its owner when he is farther than this (3 m), and stops this far (1.5 m) behind him</summary>
    internal const int FollowDistance = 300, StopDistance = 150;

    /// <summary>One mounts the horse within 3 m of it</summary>
    internal const int MountDistance = 300;

    /// <summary>Farther than this (30 m: a push, a dash, a skill that carries him) it is put beside him instead of running through the map</summary>
    internal const int TeleportDistance = 3000;

    private static readonly TimeSpan StepEvery = TimeSpan.FromMilliseconds(500);

    private readonly PlayerEntity _owner;
    private readonly byte _horseLevel;
    private TimeSpan _nextStep = TimeSpan.MinValue;

    internal HorseEntity(IAnimationManager animations, uint vid, PlayerEntity owner, byte horseLevel) : base(animations, vid)
    {
        _owner = owner;
        _horseLevel = horseLevel;
        EntityClass = HorseRules.MountVnum(horseLevel, 0);
        Empire = owner.Empire;
    }

    public override EEntityType Type => EEntityType.HORSE;

    public override byte HealthPercentage => 100;

    internal PlayerEntity Owner => _owner;

    /// <summary>The map the spawn was asked of: <see cref="Entity.Map"/> is set only when the map takes it in, on its next update</summary>
    internal Pallasite.API.Game.World.IMap? Asked { get; set; }

    /// <summary>The owner's tick: where the horse should be now. Two integer comparisons while it is near</summary>
    internal void Follow(TimeSpan clock, ServerTimestamp now)
    {
        var dx = (long)_owner.PositionX - PositionX;
        var dy = (long)_owner.PositionY - PositionY;
        var squared = dx * dx + dy * dy;
        if (squared <= (long)FollowDistance * FollowDistance) return;

        if (squared > (long)TeleportDistance * TeleportDistance)
        {
            Stop();
            // put beside him: it leaves the view of those who saw the old place and comes into the view of those who see the new one
            if (Map is Map here) here.Relocate(this, _owner.PositionX + StopDistance, _owner.PositionY);
            else Move(_owner.PositionX + StopDistance, _owner.PositionY);
            _nextStep = clock + StepEvery;
            return;
        }

        if (clock < _nextStep) return;
        _nextStep = clock + StepEvery;
        var distance = Math.Sqrt(squared);
        var stop = StopDistance / distance; // the point 1.5 m short of the owner, on the line to him
        Goto((int)(_owner.PositionX - dx * stop), (int)(_owner.PositionY - dy * stop), now);
    }

    public override void Goto(int x, int y, ServerTimestamp startAt)
    {
        Rotation = (float)Pallasite.Core.Utils.MathUtils.Rotation(x - PositionX, y - PositionY);
        base.Goto(x, y, startAt);
        // no run animation for a horse: the pace is a little above its owner's on foot, or it never catches up
        var speed = _owner.FootSpeedPerMs * 1.25;
        MovementDuration = (uint)(Pallasite.Core.Utils.MathUtils.Distance(StartPositionX, StartPositionY, TargetPositionX, TargetPositionY) / speed);
        if (NearbyEntities.Count == 0) return;

        var movement = new CharacterMoveOut
        {
            Vid = Vid,
            Rotation = (byte)(Rotation / 5),
            Argument = (byte)CharacterMovementType.WAIT,
            PositionX = TargetPositionX,
            PositionY = TargetPositionY,
            Time = ServerClock.WireMilliseconds((Map as Map)!.Clock.ElapsedAt(startAt)),
            Duration = MovementDuration
        };
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player && !_owner.IsHiddenFrom(player)) player.Connection.Send(movement);
        }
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

    public override void ShowEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_owner.Hidden && !(connection is IGameConnection { Player: { } viewer } && _owner.IsSeenBy(viewer))) return; // it follows his owner
        connection.Send(new SpawnCharacter
        {
            Vid = Vid,
            Level = _horseLevel,
            CharacterType = EEntityType.HORSE,
            Angle = Rotation,
            PositionX = PositionX,
            PositionY = PositionY,
            Class = (ushort)EntityClass,
            MoveSpeed = 100,
            AttackSpeed = 100
        });
        var language = (connection as IGameConnection)?.Locale is { } locale ? Languages.Parse(locale) ?? Language.En : Language.En;
        connection.Send(new CharacterInfo
        {
            Vid = Vid, Empire = Empire, Level = 0, Name = _owner.ShownHorseName ?? Texts.Horse.HorseOf.Format(language, _owner.Name)
        });
    }

    public override void HideEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_owner.Hidden && !(connection is IGameConnection { Player: { } viewer } && _owner.IsSeenBy(viewer))) return;
        connection.Send(new RemoveCharacter { Vid = Vid });
    }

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
