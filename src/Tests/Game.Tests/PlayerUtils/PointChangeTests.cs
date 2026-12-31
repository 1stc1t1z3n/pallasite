using System.Reflection;
using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// S2-77: a hit on a player, the regeneration and the potions move one point: they send that point
/// (<see cref="CharacterPointChange"/>, 17 bytes) and not all of them (<see cref="CharacterPoints"/>, 1 KB with a new
/// 255-point array each time). A monster's hit then allocates only its small packets, and a player's its two.
/// </summary>
[Collection(nameof(TickAllocationTests))]
public class PointChangeTests
{
    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player) Fight(int players = 1)
    {
        // a hit every 0.25 s
        var world = new TickWorld(mobs: 1, players: players, mobAttack: new Animation(0.25f, 0, 0, 0));
        var mob = world.Monsters[0];
        foreach (var p in world.Players)
        {
            p.Health = int.MaxValue;
            p.Move(mob.PositionX + 50, mob.PositionY);
        }

        world.Tick(10);
        mob.Target = world.Players[0];
        return (world, mob, world.Players[0]);
    }

    [Fact]
    public void AMonstersHit_SendsTheLifeOnly()
    {
        var (world, _, player) = Fight();
        using var _w = world;
        var connection = world.Connections[0];
        connection.Packets = [];
        var before = player.Health;

        world.Tick(10); // the first hit comes at once

        connection.Packets.OfType<CharacterPoints>().Should().BeEmpty();
        var change = connection.Packets.OfType<CharacterPointChange>().Should().ContainSingle().Subject;
        (change.Vid, change.Type).Should().Be((player.Vid, (byte)EPoint.HP));
        change.Value.Should().Be((int)player.GetPoint(EPoint.HP), "the bytes the whole points carried");
        change.Amount.Should().Be((int)(player.Health - before));
        change.Amount.Should().BeNegative();
    }

    /// <summary>
    /// A hit that kills leaves the life at 0, not below: the client reads it unsigned (-15 was 4,294,967,281). The
    /// point change and the whole points both say 0.
    /// </summary>
    [Fact]
    public void AKillingHit_LeavesTheLifeAt0_InBothPackets()
    {
        var (world, _, player) = Fight();
        using var _w = world;
        player.Health = 3; // less than any hit
        var connection = world.Connections[0];
        connection.Packets = [];

        world.Tick(10);

        player.Dead.Should().BeTrue();
        player.Health.Should().Be(0);
        var change = connection.Packets.OfType<CharacterPointChange>().Should().ContainSingle().Subject;
        (change.Value, change.Amount).Should().Be((0, -3), "it lost the 3 it had");
        player.SendPoints();
        connection.Packets.OfType<CharacterPoints>().Last().Points[(int)EPoint.HP].Should().Be(0u);
    }

    /// <summary>
    /// The life of a monster also stops at 0, and what the shares count of who hurt it is what it was: the killing hit
    /// counts up to the life it had (60 + an overkill of 500 on 100 records 100, the same as 60 + 40).
    /// </summary>
    [Theory]
    [InlineData(40)]
    [InlineData(500)]
    public void AnOverkill_CountsForTheSharesAsTheLifeLeft(int last)
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var mob = world.Monsters[0];
        var player = world.Players[0];
        mob.Health = 100;

        mob.Damage(player, EDamageType.POISON, 60);
        mob.Damage(player, EDamageType.POISON, last);

        mob.Dead.Should().BeTrue();
        mob.Health.Should().Be(0);
        // the damage table the shares are split by (the kill frees its lines, the total stays)
        var table = typeof(MonsterEntity).GetField("_damagers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mob)!;
        table.GetType().GetProperty("Total")!.GetValue(table).Should().Be(100L);
    }

    [Fact]
    public void TheRegeneration_SendsTheLifeOnly()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        player.AddAffect(300, EApplyType.MAX_HP, 1_000_000, 0, 0, 0);
        player.Health = 1;
        var connection = world.Connections[0];
        connection.Packets = [];

        for (var i = 0; i < 400 && player.Health == 1; i++) world.ServerTick(10); // every 3 s

        player.Health.Should().BeGreaterThan(1);
        connection.Packets.OfType<CharacterPoints>().Should().BeEmpty();
        var change = connection.Packets.OfType<CharacterPointChange>().Should()
            .ContainSingle(p => p.Type == (byte)EPoint.HP).Subject;
        (change.Type, change.Value, change.Amount).Should().Be(((byte)EPoint.HP, (int)player.Health, (int)player.Health - 1));
    }

    /// <summary>
    /// Rule 5: a monster's hit on a player allocates its packets only: the attack seen by the players in view
    /// (CharacterMoveOut), the DamageInfo and the life (CharacterPointChange); before S2-77 the whole points, 1,144 B
    /// a hit. The same with players in view: each packet is one object for them all.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void AMonstersHit_AllocatesOnlyItsSmallPackets(int players)
    {
        const int HITS = 400;
        var (world, _, _) = Fight(players);
        using var _w = world;
        for (var i = 0; i < 25 * 40; i++) world.Tick(10); // warm up: 40 hits
        using var idle = new TickWorld(mobs: 1, players: players, mobAttack: new Animation(0.25f, 0, 0, 0));
        foreach (var p in idle.Players) p.Health = int.MaxValue;
        for (var i = 0; i < 25 * 40; i++) idle.Tick(10);

        var hitting = AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 25 * HITS; i++) world.Tick(10);
        });
        var resting = AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 25 * HITS; i++) idle.Tick(10);
        });

        var perHit = (hitting - resting) / (double)HITS;
        perHit.Should().BeLessThanOrEqualTo(BYTES_PER_MOB_HIT, $"{perHit:F1} B per hit");
    }

    /// <summary>A player's hit on a monster allocates its two packets: the AttackBroadcast and the DamageInfo</summary>
    [Fact]
    public void APlayersHit_AllocatesOnlyItsTwoPackets()
    {
        const int HITS = 2_000;
        using var world = new TickWorld(mobs: 1, players: 10, unpacedAttacks: true);
        var mob = world.AnyMonster;
        mob.Health = long.MaxValue / 2;
        ((Entity)mob).PositionX = world.Players[0].PositionX;
        ((Entity)mob).PositionY = world.Players[0].PositionY;
        foreach (var p in world.Players) p.Health = int.MaxValue;
        var attack = new Attack { Vid = mob.Vid };
        void Hit()
        {
            world.Players[0].QueueForTheTick(new PlayerInbox.Item(attack, 0, 0));
            world.Tick(0); // no game time: the monster does not hit back
        }

        for (var i = 0; i < 100; i++) Hit();
        var bytes = AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < HITS; i++) Hit();
        });

        bytes.Should().BeLessThanOrEqualTo(HITS * BYTES_PER_PLAYER_HIT, $"{bytes / (double)HITS:F1} B per hit");
    }

    /// <summary>A player's hit on a player allocates its two packets and the life of the one hit, one object each for all in view</summary>
    [Fact]
    public void APlayersHitOnAPlayer_AllocatesOnlyItsThreePackets()
    {
        const int HITS = 2_000;
        using var world = new TickWorld(mobs: 0, players: 10, unpacedAttacks: true, firstPlayerId: 1);
        foreach (var p in world.Players)
        {
            p.Empire = p.Player.Empire = EEmpire.SHINSOO;
            p.SetPoint(EPoint.LEVEL, 50);
        }

        var victim = world.Players[1];
        victim.Empire = victim.Player.Empire = EEmpire.JINNO; // two kingdoms: the hit lands
        const long LIFE = 1_000_000_000;
        var hit = new PlayerInbox.Item(new Attack { Vid = victim.Vid }, 0, 0);
        void Hit()
        {
            victim.Health = LIFE; // nobody dies
            world.Players[0].QueueForTheTick(hit);
            world.Tick(0);
        }

        for (var i = 0; i < 100; i++) Hit();
        victim.Health.Should().BeLessThan(LIFE, "the hit lands");
        var bytes = AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < HITS; i++) Hit();
        });

        bytes.Should().BeLessThanOrEqualTo(HITS * BYTES_PER_PLAYER_HIT_ON_A_PLAYER, $"{bytes / (double)HITS:F1} B per hit");
    }

    private const int BYTES_PER_PLAYER_HIT = 48 + 32; // AttackBroadcast, DamageInfo

    private const int BYTES_PER_PLAYER_HIT_ON_A_PLAYER = BYTES_PER_PLAYER_HIT + 32; // and CharacterPointChange

    private const int BYTES_PER_MOB_HIT = 40 + 32 + 32; // CharacterMoveOut, DamageInfo, CharacterPointChange
}
