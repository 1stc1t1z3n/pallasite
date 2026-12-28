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
        player.Health = 10_000; // a hit does not kill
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

    private static string WholeFloor(int most) => Shared.Replace("\"everySeconds\": 100", $"\"goes\": \"floor\", \"most\": {most}, \"everySeconds\": 100");

    [Fact]
    public void TheWholeFloor_GoesUp_InAPartyOrNot_AndEachWhoIsNotReadyStaysBelow()
    {
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, stranger, far, low) = (OnTheFloor(), OnTheFloor(), OnTheFloor(), OnTheFloor(1));
        far.PositionX += DungeonManager.MemberRange + 100; // nobody has to be near anybody

        Break(Standing().Single(), breaker);
        Turn(manager);
        ToldExactly(stranger, Said(stranger, Texts.Dungeons.StoneRisingAll, 6)).Should().BeTrue();
        Turn(manager, 6_100);
        Turn(manager);

        _tick.World.Copies.Should().ContainSingle();
        (breaker.WarpTo is not null, stranger.WarpTo is not null, far.WarpTo is not null, low.WarpTo is not null).Should().Be((true, true, true, false));
        ToldExactly(low, Said(low, Texts.Dungeons.Level, low.Name, 5, 50)).Should().BeTrue("the one who stays reads why");
        ToldExactly(breaker, Said(breaker, Texts.Dungeons.Level, low.Name, 5, 50)).Should().BeFalse("it is no matter of the breaker");
    }

    [Fact]
    public void TheStone_WithTheServerFull_TakesNobodyAndComesBackSooner()
    {
        var (manager, _) = SharedDungeon();
        _tick.Get<IOptions<GameOptions>>().Value.Dungeons.MaxMonstersOfCopies = DungeonFile.MaxMonstersAtOnce - 1;
        var breaker = OnTheFloor();

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);
        Turn(manager);

        _tick.World.Copies.Should().BeEmpty();
        breaker.WarpTo.Should().BeNull();
        ToldExactly(breaker, Said(breaker, Texts.Dungeons.ServerBusy)).Should().BeTrue();
        ToldExactly(breaker, Said(breaker, Texts.Dungeons.StoneSooner, 20)).Should().BeTrue("the retry, not the whole wait");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDead_GoUpWithTheWholeFloor_AndPayTheDeathOnceAsync(bool warpRefused)
    {
        await ((Pallasite.API.ILoadable)_tick.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        _tick.Get<IOptions<GameOptions>>().Value.Death.OneIn = 1;
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, dead) = (OnTheFloor(), OnTheFloor(30));
        dead.Player.Experience = 500_000;
        var stone = Standing().Single();
        dead.Damage(stone, EDamageType.NORMAL, 1_000_000);
        dead.Dead.Should().BeTrue();

        Break(stone, breaker);
        Turn(manager);
        dead.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000, "nothing is taken before he goes");
        if (warpRefused) ((FakeServer)_tick.Get<IServerBase>()).Port = 0;
        Turn(manager, 6_100);

        (dead.WarpTo is null).Should().Be(warpRefused);
        var paid = dead.GetPoint(EPoint.EXPERIENCE);
        paid.Should().BeLessThan(500_000);
        dead.SettleDeathLoss(tell: false); // the logout during the warp asks this way
        dead.Respawn(town: false);
        dead.GetPoint(EPoint.EXPERIENCE).Should().Be(paid);
    }

    /// <summary>He leaves in the seconds before the warp: not carried, and the logout charges the death, once</summary>
    [Fact]
    public async Task TheDead_WhoLeaveBeforeTheWarp_PayOnceAsync()
    {
        await ((Pallasite.API.ILoadable)_tick.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        _tick.Get<IOptions<GameOptions>>().Value.Death.OneIn = 1;
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, dead) = (OnTheFloor(), OnTheFloor(30));
        dead.Player.Experience = 500_000;
        var stone = Standing().Single();
        dead.Damage(stone, EDamageType.NORMAL, 1_000_000);
        Break(stone, breaker);
        Turn(manager);

        await dead.OnDespawnAsync();
        dead.LeftTheGame = true;
        var paid = dead.GetPoint(EPoint.EXPERIENCE);
        Turn(manager, 6_100);

        paid.Should().BeLessThan(500_000);
        (dead.WarpTo is null, dead.GetPoint(EPoint.EXPERIENCE)).Should().Be((true, paid));
        breaker.WarpTo.Should().NotBeNull();
    }

    [Fact]
    public void TheDead_InADuel_StayBelow()
    {
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, dead, rival) = (OnTheFloor(), OnTheFloor(), OnTheFloor());
        var pvp = _tick.Get<PvpManager>();
        pvp.Request(dead, rival);
        pvp.Request(rival, dead);
        var stone = Standing().Single();
        dead.Damage(stone, EDamageType.NORMAL, 1_000_000);
        (dead.Dead, pvp.IsDueling(dead)).Should().Be((true, true), "setup");

        Break(stone, breaker);
        Turn(manager);
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, dead.WarpTo is not null, rival.WarpTo is not null).Should().Be((true, false, false));
    }

    [Fact]
    public void StaffWhoOnlyWatches_IsNotTakenUp_StaffStandingThereIs()
    {
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, watching, open) = (OnTheFloor(), OnTheFloor(), OnTheFloor());
        watching.Groups.Add(Guid.NewGuid());
        open.Groups.Add(Guid.NewGuid());
        watching.AddAffect(9_001, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, (uint)Pallasite.API.Game.Types.Skills.EAffectFlags.INVISIBILITY, 3600, 0, evenIfZero: true);

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, watching.WarpTo is not null, open.WarpTo is not null).Should().Be((true, false, true));
    }

    [Fact]
    public void MoreThanTheCap_TheBreakerAndHisPartyGoFirst_ThenTheNearestToTheStone()
    {
        var (manager, _) = SharedDungeon(WholeFloor(3));
        var (far, near, friend, breaker) = (OnTheFloor(), OnTheFloor(), OnTheFloor(), OnTheFloor());
        Join(breaker, friend);
        far.PositionX += 900;
        near.PositionX += 100;
        friend.PositionX += 2_000;
        breaker.PositionX += 1_500;

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, friend.WarpTo is not null, near.WarpTo is not null, far.WarpTo is not null).Should().Be((true, true, true, false));
        ToldExactly(far, Said(far, Texts.Dungeons.StoneFull, 3)).Should().BeTrue();
    }

    [Fact]
    public void TheWholeFloor_GoesUp_ThoughTheBreakerLeftTheGame()
    {
        var (manager, _) = SharedDungeon(WholeFloor(32));
        var (breaker, stranger) = (OnTheFloor(), OnTheFloor());

        Break(Standing().Single(), breaker);
        Turn(manager);
        breaker.LeftTheGame = true;
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, stranger.WarpTo is not null).Should().Be((false, true));
    }

    [Theory]
    [InlineData("\"goes\": \"all\"", "party or floor")]
    [InlineData("\"goes\": \"floor\"", "most is 1 to 32")]
    [InlineData("\"goes\": \"floor\", \"most\": 33", "most is 1 to 32")]
    [InlineData("\"most\": 8", "most is for goes floor")]
    public void AWrongWordForWhoGoesUp_IsRefused(string fields, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File(Shared.Replace("\"everySeconds\": 100", fields + ", \"everySeconds\": 100")));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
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
    [InlineData("breaker", false, true)] // another player hit the one who breaks it
    [InlineData("member", true, false)]
    [InlineData("dealt", true, false)] // a member who hit another player
    [InlineData("monster", true, true)] // a monster holds nobody
    public void AHitBetweenPlayers_HoldsThatOneBack(string who, bool breakerGoes, bool memberGoes)
    {
        var (manager, _) = SharedDungeon();
        var (breaker, member, stranger) = (OnTheFloor(30), OnTheFloor(30), OnTheFloor(30)); // above the level that is protected at home
        stranger.Empire = Pallasite.API.Game.Types.EEmpire.JINNO; // players of another kingdom may hit and be hit
        Join(breaker, member);
        var stone = Standing().Single();
        if (who == "breaker") breaker.Damage(stranger, EDamageType.NORMAL, 1).Should().NotBe(-1, "setup");
        if (who == "member") member.Damage(stranger, EDamageType.NORMAL, 1);
        if (who == "dealt") stranger.Damage(member, EDamageType.NORMAL, 1);
        if (who == "monster") (breaker.Damage(stone, EDamageType.NORMAL, 1), member.Damage(stone, EDamageType.NORMAL, 1)).Should().NotBe((-1, -1));

        Break(stone, breaker);
        Turn(manager);
        Turn(manager, 6_100);

        (breaker.WarpTo is not null, member.WarpTo is not null).Should().Be((breakerGoes, memberGoes));
    }

    [Fact]
    public void WhenTheStoneFalls_TheGroupIsToldAtOnce_ThatItGoesUp()
    {
        var (manager, _) = SharedDungeon();
        var (breaker, friend, stranger) = (OnTheFloor(), OnTheFloor(), OnTheFloor());
        Join(breaker, friend);

        Break(Standing().Single(), breaker);
        Turn(manager);

        ToldExactly(breaker, Said(breaker, Texts.Dungeons.StoneRising, 6)).Should().BeTrue();
        ToldExactly(friend, Said(friend, Texts.Dungeons.StoneRising, 6)).Should().BeTrue();
        ToldExactly(stranger, Said(stranger, Texts.Dungeons.StoneRising, 6)).Should().BeFalse();
    }

    [Theory]
    [InlineData("command")] // what /kill does
    [InlineData("monster")]
    public void AStone_BrokenByNoPlayer_TakesNobodyUp(string by)
    {
        var (manager, _) = SharedDungeon();
        var player = OnTheFloor();
        var stone = Standing().Single();
        stone.Damage(player, EDamageType.NORMAL, 1); // a player had hit it before

        if (by == "command") stone.Die();
        else stone.Damage(Floor1.SpawnMonster(42, 500, 500)!, EDamageType.NORMAL, 1_000_000);
        stone.Dead.Should().BeTrue();
        Turn(manager);
        Turn(manager, 6_100);

        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void WhenNoCopyIsFree_TheyAreTold_AndTheStoneIsBackSooner()
    {
        var (manager, _) = SharedDungeon();
        _tick.Get<IOptions<GameOptions>>().Value.Dungeons.MaxCopies = 0;
        var (breaker, friend) = (OnTheFloor(), OnTheFloor());
        Join(breaker, friend);

        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 6_100);

        ToldExactly(breaker, Said(breaker, Texts.Dungeons.NoFreeCopy)).Should().BeTrue();
        ToldExactly(friend, Said(friend, Texts.Dungeons.StoneSooner, 20)).Should().BeTrue();
        Turn(manager, 18_000);
        Standing().Should().BeEmpty();
        Turn(manager, 3_000);
        Standing().Should().ContainSingle();
    }

    [Theory]
    [InlineData("few")]
    [InlineData("left")] // the breaker left the game
    [InlineData("level")] // nobody of the level
    [InlineData("account")]
    [InlineData("address")]
    public void WhenNobodyGoesUp_ForAnotherReason_TheStoneKeepsItsTime(string why)
    {
        var (manager, _) = SharedDungeon();
        var options = _tick.Get<IOptions<GameOptions>>().Value.Dungeons;
        if (why == "few") manager = NewManager(DungeonFile.Parse("cave.json", File(Shared).Replace("\"minPlayers\": 1", "\"minPlayers\": 3")));
        if (why == "account") options.MaxLivePerAccount = 0; // as one who has as many runs as he may
        if (why == "address")
        {
            (options.MaxLivePerAccount, options.MaxLivePerAddress) = (10, 1);
            manager = NewManager(DungeonFile.Parse("cave.json", File(Shared).Replace("\"everySeconds\": 100, \"retrySeconds\": 20", "\"everySeconds\": 10, \"retrySeconds\": 2")));
            foreach (var old in Standing()) old.Die();
            Turn(manager);
            Break(Standing().Single(), OnTheFloor()); // one run from this address
            Turn(manager);
            Turn(manager, 6_100);
            Turn(manager, 4_000);
        }

        if (why == "few") { foreach (var old in Standing()) old.Die(); Turn(manager); }
        var copies = _tick.World.Copies.Count;
        var breaker = OnTheFloor(why == "level" ? 1 : 10);

        Break(Standing().Single(), breaker);
        Turn(manager);
        breaker.LeftTheGame = why == "left";
        Turn(manager, 6_100);

        _tick.World.Copies.Should().HaveCount(copies);
        ToldExactly(breaker, Said(breaker, Texts.Dungeons.StoneSooner, why == "address" ? 2 : 20)).Should().BeFalse();
        if (why is "account" or "address") ToldExactly(breaker, Said(breaker, Texts.Dungeons.TooManyOpen)).Should().BeTrue();
        if (why == "address") return; // its clock is 10 s: the turns above already show it
        Turn(manager, 25_000);
        Standing().Should().BeEmpty("not the time of a full ceiling");
        Turn(manager, 70_000);
        Standing().Should().ContainSingle();
    }

    [Fact]
    public void ATurnOfTheClock_WhileAGroupWaitsToGoUp_IsNotLost()
    {
        var (manager, _) = SharedDungeon();
        var breaker = OnTheFloor();
        Turn(manager, 97_000);
        Break(Standing().Single(), breaker);
        Turn(manager);
        Turn(manager, 3_100); // the turn at 100 s, before the group goes up
        Turn(manager, 3_100);

        Turn(manager);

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
