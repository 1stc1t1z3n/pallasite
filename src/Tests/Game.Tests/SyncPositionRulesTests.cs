using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// S2-08: one test for each check of the SyncPosition handler (the original's check), run on the
/// tick as the client's packets are. The E2E SyncPositionTests cover the broadcast, the 3 s ownership and the
/// "too far" close.
/// </summary>
public class SyncPositionRulesTests
{
    [Fact]
    public void NoHit_TheSyncIsIgnored()
    {
        using var world = new TickWorld(mobs: 1, players: 2);
        var (owner, mob) = Fighters(world);

        Sync(world, owner, (mob, mob.PositionX + 100, mob.PositionY));

        mob.PositionX.Should().Be(owner.PositionX, "a knockback comes from a hit");
        world.Connections[0].Closed.Should().BeFalse();
        world.Connections[1].Log.Should().NotContain(typeof(SyncPositionOut));
    }

    [Fact]
    public void RealHit_AllowsOneSync_TheNextNeedsAnotherHit()
    {
        using var world = new TickWorld(mobs: 1, players: 2, unpacedAttacks: true);
        var (owner, mob) = Fighters(world);
        owner.Health = 1_000_000_000; // the mob, hit, hits back
        var x = mob.PositionX;

        // the mob, hit, goes for the owner on every tick: what was synced is what the watcher got
        var watcher = world.Connections[1];
        int Synced() => watcher.Log!.Count(t => t == typeof(SyncPositionOut));

        HitAndPlace(world, owner, mob);
        Sync(world, owner, (mob, x + 100, mob.PositionY));
        Synced().Should().Be(1);

        world.Tick(60); // past "too often"
        (mob.PositionX, mob.PositionY) = (owner.PositionX, owner.PositionY);
        Sync(world, owner, (mob, x + 100, mob.PositionY));
        Synced().Should().Be(1, "that hit's knockback was synced already");

        HitAndPlace(world, owner, mob);
        Sync(world, owner, (mob, x + 100, mob.PositionY));
        Synced().Should().Be(2);
        world.Connections[0].Closed.Should().BeFalse();
    }

    [Fact]
    public void HitByAnotherPlayer_OrTooLongAgo_TheSyncIsIgnored()
    {
        using var world = new TickWorld(mobs: 1, players: 2);
        var (owner, mob) = Fighters(world);
        var other = world.Players[1];
        var x = mob.PositionX;

        mob.RecordHit(other);
        Sync(world, owner, (mob, x + 100, mob.PositionY));
        mob.PositionX.Should().Be(x, "the last hit was another player's");

        mob.RecordHit(owner);
        world.Tick(SyncPositionHandler.KnockbackWindow.TotalMilliseconds + 1);
        Sync(world, owner, (mob, x + 100, mob.PositionY));
        mob.PositionX.Should().Be(x, "the hit was more than a second ago");
        world.Connections[0].Closed.Should().BeFalse();
    }

    [Fact]
    public void PlayerVictim_OnlyWhileTheOwnerMayAttackIt()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        var (owner, victim) = (world.Players[0], world.Players[1]);
        var x = victim.PositionX;

        // as if a hit had landed: without a duel the owner may not attack it now
        victim.RecordHit(owner);
        Sync(world, owner, (victim, x + 100, victim.PositionY));

        victim.PositionX.Should().Be(x);
        world.Connections[0].Closed.Should().BeFalse();
    }

    /// <summary>Within 50 ms of the last sync: forgiven 20 times (the original's limit, never reset), then closed</summary>
    [Fact]
    public void TooOften_ForgivenTwentyTimes_TheTwentyFirstCloses()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (owner, mob) = Fighters(world);
        var x = mob.PositionX;
        mob.RecordHit(owner);
        Sync(world, owner, (mob, x + 10, mob.PositionY));
        mob.PositionX.Should().Be(x + 10);

        for (var i = 1; i <= 20; i++)
        {
            world.Tick(1); // each a new hit, 1 ms later: 21 ms in all, still under 50
            mob.RecordHit(owner);
            Sync(world, owner, (mob, x + 10 + i, mob.PositionY));
            world.Connections[0].Closed.Should().BeFalse($"forgiven ({i} of 20)");
        }

        mob.PositionX.Should().Be(x + 10, "a forgiven sync is skipped");
        owner.SyncHackCount.Should().Be(20);
        world.Tick(1);
        mob.RecordHit(owner);
        Sync(world, owner, (mob, x + 50, mob.PositionY));
        world.Connections[0].Closed.Should().BeTrue();
    }

    /// <summary>An owner more than 3500 (hundreds of units) from its victim: forgiven like "too often"</summary>
    [Fact]
    public void OwnerFarFromTheVictim_ForgivenAndSkipped()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (owner, mob) = Fighters(world);
        var x = mob.PositionX;
        mob.RecordHit(owner);
        Sync(world, owner, (mob, x + 10, mob.PositionY)); // the owner now
        world.Tick(60);

        owner.PositionX += 360_000;
        mob.RecordHit(owner);
        Sync(world, owner, (mob, x + 20, mob.PositionY));

        mob.PositionX.Should().Be(x + 10);
        owner.SyncHackCount.Should().Be(1);
        world.Connections[0].Closed.Should().BeFalse();
    }

    [Fact]
    public void NoMoveMonster_IsNotSynced()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (owner, mob) = Fighters(world);
        mob.Proto.AiFlag |= EAiFlags.NO_MOVE;
        var x = mob.PositionX;
        mob.RecordHit(owner);

        Sync(world, owner, (mob, x + 100, mob.PositionY));

        mob.PositionX.Should().Be(x);
    }

    [Theory]
    [InlineData(EEntityType.NPC)]
    [InlineData(EEntityType.WARP)]
    [InlineData(EEntityType.GOTO)]
    public void NpcWarpOrGoto_IsIgnored(EEntityType type)
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (owner, mob) = Fighters(world);
        mob.Proto.Type = type;
        var x = mob.PositionX;
        mob.RecordHit(owner);

        Sync(world, owner, (mob, x + 100, mob.PositionY));

        mob.PositionX.Should().Be(x);
    }

    [Fact]
    public void SeventeenElements_OnlyTheFirstSixteen()
    {
        using var world = new TickWorld(mobs: 17, players: 1);
        var owner = world.Players[0];
        var mobs = world.Monsters;
        foreach (var mob in mobs)
        {
            (mob.PositionX, mob.PositionY) = (owner.PositionX, owner.PositionY);
            mob.RecordHit(owner);
        }

        Sync(world, owner, [.. mobs.Select(m => (m, m.PositionX + 100, m.PositionY))]);

        mobs.Take(16).Should().OnlyContain(m => m.PositionX == owner.PositionX + 100);
        mobs[16].PositionX.Should().Be(owner.PositionX);
        world.Connections[0].Closed.Should().BeFalse();
    }

    [Fact]
    public void PositionOutsideTheMap_IsSkipped()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (owner, mob) = Fighters(world);
        (owner.PositionX, mob.PositionX) = (1000, 1000);
        mob.RecordHit(owner);

        Sync(world, owner, (mob, -500, mob.PositionY)); // 1500 away, inside the 2500

        mob.PositionX.Should().Be(1000);
        world.Connections[0].Closed.Should().BeFalse();
    }

    private static (PlayerEntity Owner, MonsterEntity Mob) Fighters(TickWorld world)
    {
        var owner = world.Players[0];
        var mob = world.Monsters[0];
        (mob.PositionX, mob.PositionY) = (owner.PositionX, owner.PositionY);
        foreach (var connection in world.Connections) connection.Log = [];
        return (owner, mob);
    }

    /// <summary>
    /// Normal hits on the tick until one lands (Damage recorded it; a roll can miss). The mob, hit, goes for the
    /// owner: put next to it before each hit and after.
    /// </summary>
    private static void HitAndPlace(TickWorld world, PlayerEntity owner, MonsterEntity mob)
    {
        for (var hits = 0; !mob.KnockbackPending; hits++)
        {
            hits.Should().BeLessThan(20);
            (mob.PositionX, mob.PositionY) = (owner.PositionX, owner.PositionY);
            owner.QueueForTheTick(new PlayerInbox.Item(new Attack { Vid = mob.Vid }, 0, 0)).Should().BeTrue();
            world.Tick(0);
        }

        (mob.PositionX, mob.PositionY) = (owner.PositionX, owner.PositionY);
    }

    private static void Sync(TickWorld world, PlayerEntity owner, params (Entity Victim, int X, int Y)[] elements)
    {
        var data = elements.SelectMany(e =>
            BitConverter.GetBytes(e.Victim.Vid).Concat(BitConverter.GetBytes(e.X)).Concat(BitConverter.GetBytes(e.Y)));
        owner.QueueForTheTick(new PlayerInbox.Item(new SyncPosition { Data = [.. data] }, 0, 0)).Should().BeTrue();
        world.Tick(0);
    }

    /// <summary>A knockback sync moves the check's start but does not fill the budget again (it did: a free burst on every hit)</summary>
    [Fact]
    public void ASyncOfAPlayer_DoesNotRefillHisMovementBudget()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var victim = world.Players[0];
        world.Tick(0);
        var (x, y) = (victim.PositionX, victim.PositionY);

        victim.AcceptClientPosition(x + 2000, y).Should().BeTrue("the first step may use the whole burst");
        victim.Sync(x + 2200, y); // a knockback of 200
        victim.PositionX.Should().Be(x + 2200);

        victim.AcceptClientPosition(x + 4200, y).Should().BeFalse("a whole burst more, 2000 units at once: the budget was spent");
    }

    private static MonsterEntity Struck(TickWorld world, PlayerEntity owner)
    {
        var mob = world.Monsters[0];
        (mob.PositionX, mob.PositionY) = (owner.PositionX + 100, owner.PositionY);
        mob.RecordHit(owner);
        return mob;
    }

    [Fact]
    public void ATrueClaim_IsKeptAsItIs()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var owner = world.Players[0];
        var mob = Struck(world, owner);
        var x = mob.PositionX;

        Sync(world, owner, (mob, x + 300, mob.PositionY));

        mob.PositionX.Should().Be(x + 300);
    }

    [Fact]
    public void AClaimThatIsTooLong_EndsAtTheLongestKnockback_AndTheAttackerIsToldTheRealEnd()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var owner = world.Players[0];
        var mob = Struck(world, owner);
        var x = mob.PositionX;
        world.Connections[0].Log = [];

        Sync(world, owner, (mob, x + 2000, mob.PositionY));

        mob.PositionX.Should().Be(x + 1300, "a monster, cut to its longest");
        world.Connections[0].Log.Should().Contain(typeof(SyncPositionOut), "his client drew 2000");
    }

    [Fact]
    public void AClaimOffTheLine_UsesTheLineFromTheAttacker()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var owner = world.Players[0];
        var mob = Struck(world, owner);
        var (x, y) = (mob.PositionX, mob.PositionY);

        Sync(world, owner, (mob, x - 100, y + 400)); // behind and to the side, away from nothing

        mob.PositionX.Should().BeGreaterThan(x, "away from the attacker");
        mob.PositionY.Should().Be(y);
    }

    [Fact]
    public void AClaimThroughAWall_OrIntoASafeZone_EndsAtTheLastFreeStep()
    {
        foreach (var attr in new[] { EMapAttributes.BLOCK, EMapAttributes.NON_PVP })
        {
            var limit = int.MaxValue;
            using var world = new TickWorld(mobs: 1, players: 1, ground: c => c.X >= limit ? attr : EMapAttributes.NONE);
            var owner = world.Players[0];
            var mob = Struck(world, owner);
            var x = mob.PositionX;
            limit = x + 200;

            Sync(world, owner, (mob, x + 900, mob.PositionY));

            mob.PositionX.Should().BeInRange(x + 150, x + 199, $"stopped before the {attr}");
        }
    }

    [Fact]
    public void TwoClaimsOfTheSameVictimInOnePacket_MoveItOnce()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var owner = world.Players[0];
        var mob = Struck(world, owner);
        var x = mob.PositionX;

        Sync(world, owner, (mob, x + 300, mob.PositionY), (mob, x + 600, mob.PositionY));

        mob.PositionX.Should().Be(x + 300, "one hit, one push");
    }
}
