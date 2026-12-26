using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Who gets what from a monster several players hurt, as the classic game: the experience (the one with the most damage, a
/// party counting as one, takes a fifth first), the drops and the alignment (docs/design/damage-split.md). Every scenario has two
/// or more attackers; the monster is level 10 with 100 experience and the players are level 10 (the whole share).
/// </summary>
public class ClassicRewardTests
{
    private static async Task<(TickWorld World, MonsterEntity Mob)> FightAsync(int players)
    {
        var world = new TickWorld(mobs: 1, players: players);
        await ((ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var mob = world.Monsters[0];
        for (var i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            p.Player.Id = (uint)(i + 1);
            p.Player.Level = 10;
            p.Player.Experience = 0;
            p.Health = int.MaxValue;
            p.Move(mob.PositionX + 100 + i * 10, mob.PositionY);
            p.TookPart();
        }

        world.Tick(10);
        mob.Health = 100;
        return (world, mob);
    }

    private static void Hit(MonsterEntity mob, PlayerEntity by, int damage) => mob.Damage(by, EDamageType.NORMAL, damage);

    [Fact]
    public async Task TheOneWithMostDamage_TakesAFifthFirst_ThenTheDamageShareOfTheRest()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);

        Hit(mob, a, 30);
        Hit(mob, b, 70); // the killing blow is the bigger one: b has the 20 %

        mob.Dead.Should().BeTrue();
        a.GetPoint(EPoint.EXPERIENCE).Should().Be(24, "80 x 30 / 100");
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(76, "20 + 80 x 70 / 100");
    }

    [Fact]
    public async Task TheKiller_IsNotTheOneWhoTakesTheFifth_WhenAnotherDidMore()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);

        Hit(mob, a, 70);
        Hit(mob, b, 30); // b kills it

        (a.GetPoint(EPoint.EXPERIENCE), b.GetPoint(EPoint.EXPERIENCE)).Should().Be((76, 24));
    }

    [Fact]
    public async Task ATie_GivesTheFifthToTheFirstToHit()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;

        Hit(mob, world.Players[1], 50);
        Hit(mob, world.Players[0], 50);

        (world.Players[0].GetPoint(EPoint.EXPERIENCE), world.Players[1].GetPoint(EPoint.EXPERIENCE)).Should().Be((40, 60));
    }

    [Fact]
    public async Task AloneOnTheMonster_TakesItAll()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;

        Hit(mob, world.Players[0], 100);

        (world.Players[0].GetPoint(EPoint.EXPERIENCE), world.Players[1].GetPoint(EPoint.EXPERIENCE)).Should().Be((100, 0));
    }

    /// <summary>A hit 40 by A, and 30 + 30 by B and C in a party: the party did 60, the most, so it takes the fifth and shares it inside</summary>
    [Fact]
    public async Task AParty_CountsAsOneForTheFifth_WithTheDamageOfItsMembersAdded()
    {
        var (world, mob) = await FightAsync(3);
        using var _w = world;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        var party = new PartyData { LeaderId = b.Player.Id, Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(c.Player.Id, c.Name)] };
        b.SetParty(party);
        c.SetParty(party);
        b.TookPart();
        c.TookPart();

        Hit(mob, a, 40);
        Hit(mob, b, 30);
        Hit(mob, c, 30);

        a.GetPoint(EPoint.EXPERIENCE).Should().Be(32, "80 x 40 / 100, and no fifth: it is not the one with the most");
        var inside = b.GetPoint(EPoint.EXPERIENCE) + c.GetPoint(EPoint.EXPERIENCE);
        inside.Should().BeGreaterThanOrEqualTo(68, "20 + 80 x 60 / 100, and the party bonus on top");
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(c.GetPoint(EPoint.EXPERIENCE));
    }
}
