using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// A kill sends each player who shares it the experience alone (CharacterPointChange, 17 bytes), not all the points
/// (CharacterPoints, 1 KB). A level or a quarter of one moves more than the experience (the life, the SP, the status
/// points), and then it is all the points.
/// </summary>
public class KillExperiencePacketTests
{
    private static async Task<(TickWorld World, MonsterEntity Mob)> PartyAsync()
    {
        var world = new TickWorld(mobs: 1, players: 2);
        await ((ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken); // the table built in
        var party = new PartyData
        {
            LeaderId = 1, Members = [.. world.Players.Select((p, i) => new PartyMember((uint)(i + 1), p.Name))]
        };
        for (var i = 0; i < world.Players.Count; i++)
        {
            var member = world.Players[i];
            member.Player.Id = (uint)(i + 1);
            member.Player.Level = 10; // the monster's: the whole share
            member.Player.Experience = 0;
            member.SetParty(party);
            member.TookPart(); // S2-68: only who took part shares
        }

        world.Tick(10);
        foreach (var connection in world.Connections) connection.Packets = [];
        return (world, world.Monsters[0]);
    }

    private static void Kill(TickWorld world, MonsterEntity mob)
    {
        mob.Health = 1;
        mob.Damage(world.Players[0], EDamageType.NORMAL, 10);
        mob.Dead.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)] // who killed it
    [InlineData(1)] // the other member
    public async Task AKill_SendsEachMemberItsExperienceOnlyAsync(int member)
    {
        var (world, mob) = await PartyAsync();
        using var _w = world;
        var player = world.Players[member];

        Kill(world, mob);

        var experience = player.GetPoint(EPoint.EXPERIENCE);
        experience.Should().BeGreaterThan(0).And.BeLessThan(player.GetPoint(EPoint.NEEDED_EXPERIENCE) / 4,
            "a share that reaches no quarter of a level");
        var packets = world.Connections[member].Packets!;
        packets.OfType<CharacterPoints>().Should().BeEmpty();
        var change = packets.OfType<CharacterPointChange>().Should()
            .ContainSingle(p => p.Type == (byte)EPoint.EXPERIENCE).Subject;
        (change.Vid, change.Value, change.Amount).Should().Be((player.Vid, (int)experience, (int)experience));
    }

    [Theory]
    [InlineData(false)] // a quarter of a level
    [InlineData(true)] // a level
    public async Task AQuarterOrALevel_SendsAllThePointsAsync(bool level)
    {
        var (world, mob) = await PartyAsync();
        using var _w = world;
        var player = world.Players[1];
        var needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
        var levelBefore = player.GetPoint(EPoint.LEVEL);
        player.Player.Experience = level ? needed - 1 : needed / 4 - 1;

        Kill(world, mob);

        player.GetPoint(EPoint.LEVEL).Should().Be(level ? levelBefore + 1 : levelBefore);
        var packets = world.Connections[1].Packets!;
        // one packet of all the points, whatever it moved
        packets.OfType<CharacterPoints>().Should().ContainSingle();
        packets.OfType<CharacterPoints>().Single().Points[(int)EPoint.EXPERIENCE].Should()
            .Be(player.GetPoint(EPoint.EXPERIENCE));
        packets.OfType<CharacterPointChange>().Should().NotContain(p => p.Type == (byte)EPoint.EXPERIENCE);
        world.Connections[0].Packets!.OfType<CharacterPoints>().Should().BeEmpty("the killer reached neither");
        // the flash, for him and for the one beside him
        foreach (var connection in world.Connections)
        {
            connection.Packets!.OfType<CharacterPointChange>().Where(p => p.Vid == player.Vid && p.Type is (byte)EPoint.LEVEL or (byte)EPoint.LEVEL_STEP)
                .Select(p => ((EPoint)p.Type, p.Amount, p.Value)).Should().Equal(level
                    ? [(EPoint.LEVEL_STEP, 0, 0), (EPoint.LEVEL, 1, (int)levelBefore + 1)]
                    : [(EPoint.LEVEL_STEP, 1, 1)]);
        }
    }

    /// <summary>One message and one status point a quarter, also when several come at once and after a level</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralQuartersAtOnce_AreToldOneByOneAsync(bool afterALevel)
    {
        var (world, _) = await PartyAsync();
        using var _w = world;
        var player = world.Players[1];
        player.RecalculateStatusPoints();
        var needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
        var next = world.Get<IExperienceManager>().GetNeededExperience((byte)(player.GetPoint(EPoint.LEVEL) + 1));
        var points = player.GetPoint(EPoint.STATUS_POINTS);
        player.Health = 1;

        player.AddPoint(EPoint.EXPERIENCE, (int)(afterALevel ? needed + next / 4 * 2 : needed / 4 * 3));

        world.Connections[0].Packets!.OfType<CharacterPointChange>().Where(p => p.Type == (byte)EPoint.LEVEL_STEP).Select(p => p.Value)
            .Should().Equal(afterALevel ? [0, 1, 2] : [1, 2, 3]);
        player.GetPoint(EPoint.STATUS_POINTS).Should().Be(points + (afterALevel ? 5u : 3u));
        player.Health.Should().Be(player.GetPoint(EPoint.MAX_HP));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SeveralLevelsAtOnce_SendAllThePointsOnceAsync(int levels)
    {
        var (world, mob) = await PartyAsync();
        using var _w = world;
        var player = world.Players[1];
        var levelBefore = player.GetPoint(EPoint.LEVEL);
        // the experience of the levels in one go: set it, then the kill adds its share
        var table = world.Get<IExperienceManager>();
        uint total = 0;
        for (var i = 0; i < levels; i++) total += table.GetNeededExperience((byte)(levelBefore + i));
        player.Player.Experience = total - 1;

        Kill(world, mob);

        player.GetPoint(EPoint.LEVEL).Should().Be(levelBefore + (uint)levels);
        world.Connections[1].Packets!.OfType<CharacterPoints>().Should().ContainSingle("all the points once, not one per level");
    }
}
