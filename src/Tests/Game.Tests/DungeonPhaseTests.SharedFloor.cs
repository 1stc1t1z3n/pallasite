using AwesomeAssertions;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Microsoft.Extensions.Options;

namespace Game.Tests;

/// <summary>A first floor shared by everybody (dungeon-pieces.md, P12): the stone, and who goes up when it falls</summary>
public sealed partial class DungeonPhaseTests
{
    private const string Shared = """ "timeLimitSeconds": 600, "sharedFloor": { "stone": 42, "x": 500, "y": 500, "everySeconds": 100, "retrySeconds": 20 } """;

    private Map Floor1 => (Map)_tick.World.GetMapByName("test_map")!;

    private (DungeonManager Manager, DungeonFile File) SharedDungeon(string json = Shared)
    {
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1; // somebody serves the warps
        _tick.Get<IOptions<GameOptions>>().Value.Portals.WarpSeconds = 0;
        var file = DungeonFile.Parse("cave.json", File(json));
        var manager = NewManager(file);
        Turn(manager);
        return (manager, file);
    }

    private DungeonManager NewManager(DungeonFile file)
    {
        var manager = new DungeonManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<DungeonManager>.Instance,
            new Microsoft.Extensions.FileProviders.NullFileProvider(), _tick.World, _tick.Get<IOptions<GameOptions>>(),
            _tick.Get<Pallasite.API.Core.Timekeeping.ServerClock>());
        manager.Set([file]);
        return manager;
    }

    private void Turn(DungeonManager manager, double ms = 100)
    {
        _tick.Tick(ms, manager.Update);
        _tick.Tick(); // what was put joins the map
    }

    private List<MonsterEntity> Standing() => Floor1.Entities.OfType<MonsterEntity>().Where(m => !m.Dead).ToList();

    private PlayerEntity OnTheFloor(int level = 10)
    {
        var player = Player(Floor1, level, enter: false);
        (player.PositionX, player.PositionY) = Corner(Floor1, 500, 500);
        return player;
    }

    private static void Join(params PlayerEntity[] members)
    {
        var party = new Pallasite.API.Game.Party.PartyData
        {
            LeaderId = members[0].Player.Id, Members = [.. members.Select(m => new Pallasite.API.Game.Party.PartyMember(m.Player.Id, m.Name))]
        };
        foreach (var member in members) member.SetParty(party);
    }

    private static void Break(MonsterEntity stone, PlayerEntity by)
    {
        stone.Damage(by, EDamageType.NORMAL, 1_000_000);
        stone.Dead.Should().BeTrue();
    }

    [Fact]
    public void TheStone_Falls_AndTheGroupOfTheBreakerGoesUp_Once_SixSecondsLater()
    {
        var (manager, _) = SharedDungeon();
        var stone = Standing().Should().ContainSingle().Subject;
        var (breaker, friend, stranger) = (OnTheFloor(), OnTheFloor(), OnTheFloor());
        Join(friend, breaker); // the one who breaks need not lead

        Break(stone, breaker);
        Turn(manager);
        Turn(manager, 5_000);
        _tick.World.Copies.Should().BeEmpty("there is time to pick up what fell");
        Turn(manager, 1_100);
        Turn(manager);

        _tick.World.Copies.Should().ContainSingle();
        (breaker.WarpTo is not null, friend.WarpTo is not null, stranger.WarpTo is not null).Should().Be((true, true, false));
    }

    [Fact]
    public void TwoGroupsOnOneStone_InOneTick_OnlyTheLastBlowGoesUp()
    {
        var (manager, _) = SharedDungeon();
        var stone = Standing().Single();
        var (first, last) = (OnTheFloor(), OnTheFloor());

        stone.Damage(first, EDamageType.NORMAL, 1);
        Break(stone, last);
        stone.Damage(first, EDamageType.NORMAL, 1_000_000); // too late: it is down
        Turn(manager);
        Turn(manager, 6_100);

        _tick.World.Copies.Should().ContainSingle();
        (first.WarpTo is not null, last.WarpTo is not null).Should().Be((false, true));
    }

    [Theory]
    [InlineData("dead")]
    [InlineData("far")]
    [InlineData("low")]
    public void AMemberWhoIsNotReady_StaysBelow_AndTheOthersGoUp(string why)
    {
        var (manager, _) = SharedDungeon();
        var (breaker, other) = (OnTheFloor(), OnTheFloor(why == "low" ? 1 : 10));
        Join(breaker, other);
        if (why == "far") other.PositionX += DungeonManager.MemberRange + 100;
        if (why == "dead") other.Die();

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, other.WarpTo is not null).Should().Be((true, false));
    }

    [Fact]
    public void TheStone_ComesOnItsOwnClock_AndNeverTwice()
    {
        var (manager, _) = SharedDungeon();
        Turn(manager, 100_000);
        var stone = Standing().Should().ContainSingle("the one that stands is the only one").Subject;

        Turn(manager, 10_000);
        Break(stone, OnTheFloor());
        Turn(manager);
        Turn(manager, 80_000);
        Standing().Should().BeEmpty("the clock runs from its own start, not from the fall");
        Turn(manager, 10_000);

        Standing().Should().ContainSingle();
    }

    [Theory]
    [InlineData("full")] // every copy is taken
    [InlineData("alone")] // too few of the group
    public void WhenNobodyCanGoUp_TheyAreTold_AndTheStoneIsBackSooner(string why)
    {
        var (manager, _) = SharedDungeon();
        if (why == "full") _tick.Get<IOptions<GameOptions>>().Value.Dungeons.MaxCopies = 0;
        else (manager, _) = (NewManager(DungeonFile.Parse("cave.json", File(Shared).Replace("\"minPlayers\": 1", "\"minPlayers\": 3"))), default(DungeonFile));
        if (why != "full") { foreach (var old in Standing()) old.Die(); Turn(manager); }
        var (breaker, friend) = (OnTheFloor(), OnTheFloor());
        Join(breaker, friend);

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);

        _tick.World.Copies.Should().BeEmpty();
        ToldExactly(friend, Said(friend, Texts.Dungeons.StoneSooner, 20)).Should().BeTrue();
        ToldExactly(breaker, why == "full" ? Said(breaker, Texts.Dungeons.NoFreeCopy) : Said(breaker, Texts.Dungeons.Members, 3, 4)).Should().BeTrue();
        Turn(manager, 18_000);
        Standing().Should().BeEmpty();
        Turn(manager, 3_000);
        Standing().Should().ContainSingle();
    }

    [Fact]
    public void AfterARestart_AStoneStandsAtOnce_AndNobodyIsTakenUpForTheOldOne()
    {
        var (manager, file) = SharedDungeon();
        var breaker = OnTheFloor();
        Break(Standing().Single(), breaker);
        Turn(manager);

        var again = NewManager(file);
        Turn(again, 6_100);

        _tick.World.Copies.Should().BeEmpty("nothing of it was kept");
        Standing().Should().ContainSingle();
    }

    [Fact]
    public void TheGuard_OfASharedFloor_MakesNoCopy_AndSaysWhereTheStoneIs()
    {
        var (manager, file) = SharedDungeon();
        var player = OnTheFloor();

        manager.TryEnter(player, file).Should().BeFalse();
        ToldExactly(player, Said(player, Texts.Dungeons.StoneStands)).Should().BeTrue();
        Break(Standing().Single(), OnTheFloor());
        Turn(manager);
        manager.TryEnter(player, file).Should().BeFalse();
        ToldExactly(player, Said(player, Texts.Dungeons.StoneBackIn, 2)).Should().BeTrue();

        _tick.World.Copies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("\"stone\": 0")]
    [InlineData("\"stone\": 42, \"everySeconds\": 9")]
    [InlineData("\"stone\": 42, \"everySeconds\": 100, \"retrySeconds\": 101")]
    [InlineData("\"stone\": 42, \"afterSeconds\": 61")]
    public void ASharedFloor_ThatIsWrong_StopsTheStart(string floor)
    {
        var act = () => DungeonFile.Parse("cave.json", File($$""" "timeLimitSeconds": 600, "sharedFloor": { {{floor}}, "x": 1, "y": 1 } """));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("sharedFloor");
    }
}
