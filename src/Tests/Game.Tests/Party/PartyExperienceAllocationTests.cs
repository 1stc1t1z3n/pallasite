using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Allocation guard for the experience of a kill (rule 5), on the thread that runs it, in the style of
/// <see cref="AttackAllocationTests"/>: working out who shares a kill and how much each gets allocates nothing, alone
/// or in a party (the packets that tell the members their points are the same ones a solo kill always sent).
/// </summary>
public class PartyExperienceAllocationTests
{
    private const int KILLS = 1000;

    private static long Measure(Action kill)
    {
        for (var i = 0; i < 100; i++) kill(); // JIT, and the one buffer
        return AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < KILLS; i++) kill();
        });
    }

    [Fact]
    public void WorkingOutTheShares_AllocatesNothing_Alone()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var mob = (MonsterEntity)world.AnyMonster;
        var killer = world.Players[0];

        Measure(() => Share(mob, killer)).Should().Be(0);
    }

    [Fact]
    public void WorkingOutTheShares_AllocatesNothing_InAPartyOfThree()
    {
        using var world = new TickWorld(mobs: 1, players: 3);
        var mob = (MonsterEntity)world.AnyMonster;
        for (var i = 0; i < world.Players.Count; i++) world.Players[i].Player.Id = (uint)(i + 1);
        var party = new PartyData
        {
            LeaderId = world.Players[0].Player.Id,
            Members = [.. world.Players.Select(p => new PartyMember(p.Player.Id, p.Name))],
        };
        foreach (var player in world.Players)
        {
            player.SetParty(party);
            player.Map = mob.Map;
            player.PositionX = mob.PositionX;
            player.PositionY = mob.PositionY;
            player.TookPart(); // S2-68: only who took part shares
        }

        var killer = world.Players[0];
        Share(mob, killer).Should().Be(3, "everybody is near the kill");

        Measure(() => Share(mob, killer)).Should().Be(0);
    }

    private static int Share(MonsterEntity mob, PlayerEntity killer)
    {
        Span<int> shares = stackalloc int[PartyData.MaxMembers];
        var count = mob.KillShares(killer, shares);
        var members = killer.NearBuffer;
        for (var i = 0; i < count; i++) members[i] = null;
        return count;
    }
}
