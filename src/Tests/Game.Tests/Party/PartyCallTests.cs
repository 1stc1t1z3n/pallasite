using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>CG-19: the guards of the leader's call of a member, and the choice of the place (docs/design/social/party-roles.md)</summary>
public class PartyCallTests
{
    private sealed class Walls
    {
        public (int X, int Y) Center;
        public bool Ring; // a thin ring all around it
        public bool GapWest; // with a gap in the west
    }

    private sealed class Setup : IDisposable
    {
        public Walls Walls { get; } = new();
        public TickWorld World { get; }
        public PlayerEntity Leader => World.Players[0];
        public PlayerEntity Member => World.Players[1];

        public Setup()
        {
            var walls = Walls;
            World = new TickWorld(mobs: 0, players: 2, firstPlayerId: 7, ground: c =>
            {
                var (dx, dy) = ((int)c.X - walls.Center.X, (int)c.Y - walls.Center.Y);
                var d = Math.Sqrt((double)dx * dx + (double)dy * dy);
                var gap = walls.GapWest && dx < 0 && Math.Abs(dy) < 40;
                return walls.Ring && !gap && d is >= 100 and < 200 ? EMapAttributes.BLOCK : EMapAttributes.NONE;
            });
            World.Connections[0].Packets = [];
            World.Connections[1].Packets = [];
            // the passives are given when the skills are loaded from the database, which this world has not
            typeof(Pallasite.Game.Skills.PlayerSkills).GetMethod("AssignDefaultPassiveSkills", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Leader.Skills, null);
            Leader.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20);
            var party = World.Get<IPartyManager>().Join(Leader.Player.Id, Leader.Name, Member.Player.Id, Member.Name, out _)!;
            Leader.SetParty(party);
            Member.SetParty(party);
            Member.PositionX = Leader.PositionX + 3_000;
            Member.PositionY = Leader.PositionY;
            Walls.Center = (Leader.PositionX, Leader.PositionY);
        }

        public bool LeaderSaid(string english, string portuguese) =>
            World.Connections[0].Packets!.OfType<ChatOutcoming>().Any(m => m.Message.Contains(english, StringComparison.Ordinal) || m.Message.Contains(portuguese, StringComparison.Ordinal));

        public string Heard => string.Join(" | ", World.Connections[0].Packets!.Select(x => x is ChatOutcoming c ? c.Message : x.GetType().Name));

        public void Dispose() => World.Dispose();
    }

    private static T Fake<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    [Fact]
    public void AMemberWithATradeOrAShopOpen_IsNotAsked_AndTheLeaderIsTold()
    {
        foreach (var open in new Action<PlayerEntity>[]
                 {
                     p => p.Trade = Fake<Pallasite.Game.PlayerUtils.Trade>(),
                     p => p.OwnShop = Fake<Pallasite.Game.Shops.PrivateShop>(),
                 })
        {
            using var setup = new Setup();
            open(setup.Member);

            setup.Leader.CallMember(setup.Member);

            setup.LeaderSaid("is busy", "ocupado").Should().BeTrue(setup.Heard);
            setup.Member.CallTimeoutArmed.Should().BeFalse("nobody was asked");
        }
    }

    [Fact]
    public void ALeaderWithATradeOpen_CannotCall()
    {
        using var setup = new Setup();
        setup.Leader.Trade = Fake<Pallasite.Game.PlayerUtils.Trade>();

        setup.Leader.CallMember(setup.Member);

        setup.LeaderSaid("You are busy", "Estás ocupado").Should().BeTrue(setup.Heard);
        setup.Member.CallTimeoutArmed.Should().BeFalse();
    }

    [Fact]
    public void ThePlace_IsNotBehindAThinWall_ThePathToItIsFree()
    {
        using var setup = new Setup();
        // a thin ring of wall around the leader with one gap, in the west: every other place is free ground behind the wall, but the walk to it is not
        setup.Walls.Ring = true;
        setup.Walls.GapWest = true;

        setup.Member.TryPlaceBeside(setup.Leader, out var x, out var y).Should().BeTrue("the gap is open");

        var (cx, cy) = setup.Walls.Center;
        (x - cx).Should().BeLessThan(-200, "west, through the gap");
        Math.Abs(y - cy).Should().BeLessThan(40);
    }

    [Fact]
    public void WithARingOfWallAround_NoPlaceIsFree()
    {
        using var setup = new Setup();
        setup.Walls.Ring = true;

        setup.Member.TryPlaceBeside(setup.Leader, out _, out _).Should().BeFalse();
        setup.Leader.CallMember(setup.Member);
        setup.LeaderSaid("no place", "Não há onde").Should().BeTrue($"the leader is told: {setup.Heard}");
        setup.Member.CallTimeoutArmed.Should().BeFalse();
    }
}
