using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// A stunned player: the client sends no step, hit, shot, skill or order to mount while it lasts, so the server refuses them and counts nothing as abuse.
/// What an honest client may still do (chat, closing windows, using items) is not changed
/// </summary>
public class StunChecksTests
{
    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Scene()
    {
        var world = new TickWorld(mobs: 1, players: 2, dice: new Random(1), firstPlayerId: 1);
        var (player, mob) = (world.Players[0], world.Monsters[0]);
        mob.Proto.Level = 5;
        mob.Proto.Type = EEntityType.MONSTER;
        mob.Proto.MoveSpeed = 160;
        mob.Proto.AttackSpeed = 130;
        mob.Proto.DamageRange[0] = 40;
        mob.Proto.DamageRange[1] = 60;
        world.Tick(10);
        player.Random = FixedRandom.Highest;
        return (world, player, mob);
    }

    private static long Hit(TickWorld world, PlayerEntity player, MonsterEntity mob)
    {
        mob.Health = 1_000_000_000;
        mob.Stop();
        mob.PositionX = player.PositionX + 100;
        mob.PositionY = player.PositionY;
        var before = mob.Health;
        AttackHandler.Apply(world.Connections[0], new Pallasite.API.Packets.Attack { Vid = mob.Vid },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AttackHandler>.Instance, world.Get<Pallasite.Game.PvpManager>());
        return before - mob.Health;
    }

    [Fact]
    public void AStunnedPlayer_DoesNotHit_AndAFreeOneDoes()
    {
        var (world, player, mob) = Scene();
        using var _w = world;
        player.StartStun(TimeSpan.FromSeconds(5));

        Hit(world, player, mob).Should().Be(0);
        player.IsDisabled.Should().BeTrue();
    }

    [Fact]
    public void AFreePlayer_Hits()
    {
        var (world, player, mob) = Scene();
        using var _w = world;

        Hit(world, player, mob).Should().BePositive();
    }

    [Fact]
    public void AStunnedPlayer_UsesNoSkill_ByTheTimerAlone()
    {
        var (world, player, _) = Scene();
        using var _w = world;
        player.CannotUseSkills.Should().BeFalse();

        player.StartStun(TimeSpan.FromSeconds(5));

        player.CannotUseSkills.Should().BeTrue();
    }

    [Fact]
    public void AStunnedPlayer_DoesNotMount()
    {
        var (world, player, _) = Scene();
        using var _w = world;
        player.StartStun(TimeSpan.FromSeconds(5));

        player.GetOnHorse().Should().Be(Pallasite.Game.Texts.Horse.CannotMount);
    }

    [Fact]
    public void AStep_OfAStunnedPlayer_IsPutBackWhereHeStands_AndIsNoAbuseHoweverManyCome()
    {
        var (world, player, _) = Scene();
        using var _w = world;
        player.StartStun(TimeSpan.FromSeconds(5));
        var (x, y) = (player.PositionX, player.PositionY);

        world.Connections[0].Packets = [];
        for (var i = 0; i < 200; i++) player.AcceptClientPosition(x + 40, y).Should().BeFalse();

        (player.PositionX, player.PositionY).Should().Be((x, y));
        world.Connections[0].Closed.Should().BeFalse("a step on its way when the stun came is no abuse");
        world.Connections[0].Packets!.OfType<Pallasite.API.Packets.RemoveCharacter>().Should().ContainSingle(
            "everybody near is shown him again once for a bunch of steps, not for each");
    }

    [Fact]
    public void AStunThatCameBackAtLogin_HasNoTimer_Disables_AndEndsWithItsAffect()
    {
        var (world, player, _) = Scene();
        using var _w = world;
        typeof(PlayerEntity).GetField("_loadedAffects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(player, new[] { new Pallasite.Game.Persistence.AffectData(PlayerEntity.StunAffect, 0, 0, (uint)EAffectFlags.STUN, 2, 0) });

        player.RestoreAffects();

        (player.IsStunned, player.IsDisabled).Should().Be((false, true), "no timer, but the affect holds him");
        world.ServerTick(3_000, maxDelta: 3_000);
        player.IsDisabled.Should().BeFalse("the affect ended by its own time: nobody is left stuck");
    }
}
