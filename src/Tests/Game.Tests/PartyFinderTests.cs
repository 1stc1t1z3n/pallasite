using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PartyFinding;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>The party finder (PF-01) with a false clock and a made-up world: the rules of section 3 of docs/design/party-finder.md</summary>
public sealed class PartyFinderTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly PartyManager _parties;
    private readonly PartyFinder _finder;
    private readonly Dictionary<uint, FinderPlayer?> _players = [];
    private readonly Dictionary<uint, List<uint>> _enemies = [];
    private readonly List<(uint Pid, FinderNote Note)> _told = [];
    private readonly List<(uint Pid, FinderCode Code)> _asksEnded = [];
    private readonly PartyFinderOptions _options = new() { Enabled = true };
    private uint _next = 1000;

    private static readonly FinderTarget Boss = new(0, TargetKind.Boss, "map_a", "map_a", 691, "Boss", 40, 0, 0, 1, 8, 600, 600);

    /// <summary>A dungeon of the future: 30 to 40, two to four players</summary>
    private static readonly FinderTarget Dungeon = new(1, TargetKind.Dungeon, "dg_a", "map_b", 0, "Dungeon", 0, 30, 40, 2, 4, 0, 0);

    public PartyFinderTests()
    {
        _parties = new PartyManager(_time);
        var host = new FinderHost
        {
            Find = pid => _players.GetValueOrDefault(pid),
            EnemiesOf = guild => _enemies.GetValueOrDefault(guild) ?? [],
            Admit = (leader, asker) =>
            {
                var (l, a) = (_players[leader]!.Value, _players[asker]!.Value);
                var error = PartyRules.CheckJoin(l.Empire, l.Level, a.Empire, a.Level, _parties.GetPartyByMemberId(asker) is not null,
                    _parties.GetPartyByMemberId(leader)?.Members.Count ?? 0);
                return error != PartyJoinError.None ? error : _parties.Join(leader, l.Name, asker, a.Name, out _) is null ? PartyJoinError.AlreadyInParty : PartyJoinError.None;
            },
            Targets = () => [Boss, Dungeon],
            Drops = (_, _) => [],
            Item = _ => null,
            Tell = (pid, note) => _told.Add((pid, note)),
            AskEnded = (pid, code) => _asksEnded.Add((pid, code)),
            Mine = (pid, mine) => _pushedMine.Add((pid, mine)),
        };
        _finder = new PartyFinder(_time, _parties, host, _options, numbers: () => _next++);
        _finder.Load();
    }

    private readonly List<(uint Pid, MineView Mine)> _pushedMine = [];

    private FinderPlayer Add(uint pid, byte level = 40, EEmpire empire = EEmpire.CHUNJO, uint? guild = null, bool visible = true)
    {
        var player = new FinderPlayer(pid, new Guid((int)pid, 0, 0, new byte[8]), "P" + pid, 1, level, empire, guild, visible, false, false, false, null);
        _players[pid] = player;
        return player;
    }

    private FinderPlayer Me(uint pid) => _players[pid]!.Value;

    private void Change(uint pid, Func<FinderPlayer, FinderPlayer> change) => _players[pid] = change(Me(pid));

    private void Seconds(double seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        _finder.Update();
    }

    private uint List(uint leader, ushort target = 0)
    {
        var result = _finder.List(Me(leader), target);
        result.Code.Should().Be(FinderCode.Ok);
        return result.Number;
    }

    /// <summary>Asks and gets accepted, as another account each time</summary>
    private void Join(uint leader, uint number, uint asker)
    {
        var ask = _finder.AskToJoin(Me(asker), number);
        ask.Code.Should().Be(FinderCode.Ok);
        _finder.Accept(Me(leader), ask.Number).Code.Should().Be(FinderCode.Ok);
    }

    // ---- the catalogue ----------------------------------------------------------------------------------------

    [Fact]
    public void TheCatalogue_HasTheBossesOfTheMaps_AloneInAGroupOrOnTwoMaps_NotMetinsOrBossesWithoutASpawn()
    {
        MonsterData Mob(uint id, EEntityType type = EEntityType.MONSTER, EMonsterLevel rank = EMonsterLevel.BOSS) =>
            new() { Id = id, Type = type, Rank = (byte)rank, Level = 50, TranslatedName = "Mob " + id };
        var monsters = new[] { Mob(1), Mob(2, rank: EMonsterLevel.KING), Mob(3), Mob(4, EEntityType.STONE, EMonsterLevel.KING), Mob(5, rank: EMonsterLevel.KNIGHT), Mob(6) }.ToDictionary(m => m.Id);
        var groups = new Dictionary<uint, SpawnGroup> { [10] = new() { Id = 10, Leader = 5, Members = [new SpawnMember { Id = 2 }] } };
        SpawnPoint Spawn(ESpawnPointType type, uint id, int respawn = 600) => new() { Type = type, Monster = id, RespawnTime = respawn };

        var targets = FinderCatalogue.Bosses(
            [("map_b", [Spawn(ESpawnPointType.MONSTER, 1), Spawn(ESpawnPointType.GROUP, 10), Spawn(ESpawnPointType.MONSTER, 4)]),
             ("map_a", [Spawn(ESpawnPointType.MONSTER, 1, 300), Spawn(ESpawnPointType.MONSTER, 1, 900), Spawn(ESpawnPointType.MONSTER, 3)])],
            groups.GetValueOrDefault, _ => null, monsters.GetValueOrDefault);

        // the order of the map, then of the monster; 6 has no spawn, 5 is no boss, 4 is a metin
        targets.Select(t => (t.Map, t.Monster)).Should().Equal(("map_a", 1u), ("map_a", 3u), ("map_b", 1u), ("map_b", 2u));
        targets.Select(t => (int)t.Number).Should().Equal(0, 1, 2, 3);
        targets[0].Should().BeEquivalentTo(new { Kind = TargetKind.Boss, RespawnMin = 300, RespawnMax = 900, MinPlayers = (byte)1, MaxPlayers = (byte)8, Name = "Mob 1" });
    }

    [Fact]
    public void ABossOnAMapWithALongName_HasNoEntry_AndTheStartSaysSo()
    {
        var warnings = new List<string>();
        var targets = FinderCatalogue.Bosses([(new string('m', 33), [new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 1 }])], _ => null, _ => null,
            _ => new MonsterData { Id = 1, Rank = (byte)EMonsterLevel.BOSS }, warnings.Add);
        targets.Should().BeEmpty();
        warnings.Should().ContainSingle();
    }

    // ---- listing: each refusal of section 3 -------------------------------------------------------------------

    [Fact]
    public void Listing_SwitchedOff_IsClosed_AndNothingIsKept()
    {
        Add(1);
        _options.Enabled = false;
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Closed);
        _finder.Listings.Should().Be(0);
    }

    [Fact]
    public void Listing_RefusesInTheOrderOfTheRules()
    {
        Add(1);
        Add(2);
        Add(3, level: 80);
        Add(4);
        _parties.Join(1, "P1", 2, "P2", out _);

        _finder.List(Me(2), 0).Code.Should().Be(FinderCode.LeaderOnly); // 1: a member who does not lead
        _finder.List(Me(1), 9).Code.Should().Be(FinderCode.NoTarget); // 2: a target that does not exist
        _finder.List(Me(1), 9).CountsAsAbuse.Should().BeTrue();

        _parties.Join(1, "P1", 3, "P3", out _);
        _finder.List(Me(1), 1).Should().Be(new FinderResult(FinderCode.LevelRange, Name: "P3")); // 2: a dungeon filters by its range, and says who is out of it

        Change(2, p => p with { InPlace = true });
        _finder.List(Me(1), 0).Should().Be(new FinderResult(FinderCode.InPlace, Name: "P2")); // 2: a member in a copy or an arena
        Change(2, p => p with { InPlace = false });

        Change(1, p => p with { RefusesParty = true });
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Blocks); // 4
        Change(1, p => p with { RefusesParty = false, Busy = Reason.Trade });
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Busy); // 5: WhyNot
        Change(1, p => p with { Busy = null, Fighting = true });
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Fighting); // 5: a duel or a war fight
        Change(1, p => p with { Fighting = false });
        _finder.Listings.Should().Be(0);

        List(1);
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.AlreadyListed);
    }

    [Fact]
    public void Listing_NeedsRoom_AndAPartyOfFourFillsADungeonOfFour()
    {
        for (uint i = 1; i <= 5; i++) Add(i);
        _parties.Join(1, "P1", 2, "P2", out _);
        _parties.Join(1, "P1", 3, "P3", out _);
        _parties.Join(1, "P1", 4, "P4", out _);
        _finder.List(Me(1), 1).Code.Should().Be(FinderCode.Full); // four of four
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void Listing_WhileFightingMonstersAndWithAnotherWaitingIsAllowed_ButNotWithinThirtySecondsOfAnEnd()
    {
        Add(1);
        List(1);
        _finder.Stop(1).Code.Should().Be(FinderCode.Ok);
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.ListWait);
        Seconds(29);
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.ListWait);
        Seconds(2);
        _finder.List(Me(1), 0).Code.Should().Be(FinderCode.Ok);
    }

    // ---- asking -----------------------------------------------------------------------------------------------

    [Fact]
    public void Asking_ABossHasNoLevelRange_ButAnInvitationDoes()
    {
        Add(1, level: 90); // a boss 40 levels below him lists
        Add(2, level: 59); // 31 levels from the leader
        Add(3, level: 60);
        var number = List(1);

        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.LevelGap);
        var ask = _finder.AskToJoin(Me(3), number);
        ask.Code.Should().Be(FinderCode.Ok);
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void Asking_RefusesWhatIsHisOwn_WithTheReasonHeReads()
    {
        Add(1);
        Add(2);
        Add(3);
        Add(4);
        Add(5, empire: EEmpire.SHINSOO);
        var number = List(1);

        _finder.AskToJoin(Me(5), number).Code.Should().Be(FinderCode.NotFound); // another kingdom: as if it did not exist
        _finder.AskToJoin(Me(5), 777).Code.Should().Be(FinderCode.NotFound);
        _finder.AskToJoin(Me(2), 777).CountsAsAbuse.Should().BeTrue();
        Change(2, p => p with { InPlace = true });
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.InPlace);
        Change(2, p => p with { InPlace = false, Busy = Reason.Shop });
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Busy);
        Change(2, p => p with { Busy = null, Fighting = true });
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Fighting);
        Change(2, p => p with { Fighting = false });
        _parties.Join(3, "P3", 4, "P4", out _);
        _finder.AskToJoin(Me(4), number).Code.Should().Be(FinderCode.InParty);
        List(3);
        _finder.AskToJoin(Me(3), number).Code.Should().Be(FinderCode.InParty); // he leads a party: the party rule is the first
        _finder.Stop(3);
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void Asking_WhatIsOfTheLeaderIsOneAnswer()
    {
        Add(1);
        Add(2);
        var number = List(1);
        Change(1, p => p with { Fighting = true });
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.TryLater);
        Change(1, p => p with { Fighting = false });
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void ASecondAsk_IsRefused_AndOneAfterWithdrawingIsTaken()
    {
        Add(1);
        Add(2);
        var first = List(1);
        Add(3);
        var second = List(3);

        var ask = _finder.AskToJoin(Me(2), first);
        ask.Code.Should().Be(FinderCode.Ok);
        _finder.AskToJoin(Me(2), second).Code.Should().Be(FinderCode.AskOpen);
        _finder.Withdraw(Me(2).Account).Code.Should().Be(FinderCode.Ok);
        _finder.AskToJoin(Me(2), second).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void AnAccount_AsksFiveATimeAMinute_AndAnAccountDoesNotClearItByAnotherCharacter()
    {
        Add(1);
        var number = List(1);
        for (uint i = 0; i < 5; i++)
        {
            Add(10 + i);
            _finder.AskToJoin(Me(10 + i), number).Code.Should().Be(FinderCode.Ok); // each has his own account: all open
        }

        // one account, five asks that end at once, the sixth within the minute
        var account = new Guid(7, 0, 0, new byte[8]);
        for (uint i = 0; i < 6; i++) _players[50 + i] = new FinderPlayer(50 + i, account, "Q" + i, 1, 40, EEmpire.CHUNJO, null, true, false, false, false, null);

        for (uint i = 0; i < 5; i++)
        {
            Add(70 + i);
            var other = List(70 + i);
            _finder.AskToJoin(Me(50 + i), other).Code.Should().Be(FinderCode.Ok);
            _finder.Withdraw(account).Code.Should().Be(FinderCode.Ok);
        }

        _finder.AskToJoin(Me(55), number).Code.Should().Be(FinderCode.AskLimit); // another character, the same account
        Seconds(61);
        _finder.AskToJoin(Me(55), number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void AfterARefusalOrNoAnswer_TheSameLeadersAccountIsAskedAgainOnlyAfterFiveMinutes()
    {
        Add(1);
        Add(2);
        var number = List(1);
        var ask = _finder.AskToJoin(Me(2), number);
        _finder.Refuse(1, ask.Number).Code.Should().Be(FinderCode.Ok);
        _asksEnded.Should().Equal((2u, FinderCode.Refused));
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.PairWait);
        Seconds(299);
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.PairWait);
        Seconds(2);
        // the listing lived 301 s: still there, and the ask is taken
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void RefuseAll_EndsEveryAskAtOnce()
    {
        Add(1);
        var number = List(1);
        for (uint i = 2; i <= 5; i++)
        {
            Add(i);
            _finder.AskToJoin(Me(i), number).Code.Should().Be(FinderCode.Ok);
        }

        _finder.RefuseAll(1).Code.Should().Be(FinderCode.Ok);
        _finder.AsksOf(1).Should().BeEmpty();
        _asksEnded.Should().HaveCount(4).And.OnlyContain(e => e.Code == FinderCode.Refused);
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.PairWait);
    }

    // ---- accepting --------------------------------------------------------------------------------------------

    [Fact]
    public void Accepting_ChecksEverythingAgain_AndOnlyGoneCountsOfWhyNot()
    {
        Add(1);
        Add(2);
        Add(3);
        var number = List(1);
        var ask = _finder.AskToJoin(Me(2), number);
        var other = _finder.AskToJoin(Me(3), number);

        _players[2] = null; // he is changing map
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.NotNow);
        Add(2);
        Change(2, p => p with { Level = 100 });
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.NotNow); // one answer, whatever keeps him out
        Change(2, p => p with { Level = 40, Busy = Reason.Dialog }); // WhyNot is not asked again: joining moves no items
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.Ok);
        _parties.GetPartyByMemberId(2).Should().NotBeNull();
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.Gone); // a second click on what was just accepted: gone, no abuse
        _finder.Accept(Me(1), other.Number).Code.Should().Be(FinderCode.Ok);
        _finder.Accept(Me(3), other.Number).Code.Should().Be(FinderCode.Gone); // not his listing, and the ask just ended: a late click
    }

    [Fact]
    public void AloneListsAndAccepts_UntilTheTargetsMost_ThenOneLeaves()
    {
        Add(1);
        var number = List(1);
        for (uint i = 2; i <= 8; i++)
        {
            Add(i);
            Join(1, number, i);
        }

        _parties.GetPartyByMemberId(1)!.Members.Should().HaveCount(8);
        _finder.Parties(Me(1), 0).Should().BeEmpty(); // full: out of the list
        Add(9);
        _finder.AskToJoin(Me(9), number).Code.Should().Be(FinderCode.Full);

        _parties.RemoveMember(_parties.GetPartyByMemberId(1)!, 8);
        Seconds(1);
        _finder.Parties(Me(9), 0).Should().ContainSingle(p => p.Number == number);
        _finder.AskToJoin(Me(9), number).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void WhenItBecomesFull_TheOtherAsksEnd_AndTheyAreTold()
    {
        Add(1);
        var number = List(1);
        for (uint i = 2; i <= 7; i++)
        {
            Add(i);
            Join(1, number, i); // seven in
        }

        Add(8);
        Add(9);
        var accepted = _finder.AskToJoin(Me(8), number);
        _finder.AskToJoin(Me(9), number);
        _finder.Accept(Me(1), accepted.Number).Code.Should().Be(FinderCode.Ok);
        _asksEnded.Should().Contain((9u, FinderCode.Full));
    }

    // ---- ends -------------------------------------------------------------------------------------------------

    [Fact]
    public void AnAsk_EndsAtSixtySeconds_NotBefore()
    {
        Add(1);
        Add(2);
        var number = List(1);
        _finder.AskToJoin(Me(2), number);
        Seconds(59);
        _finder.AsksOf(1).Should().HaveCount(1);
        Seconds(2);
        _finder.AsksOf(1).Should().BeEmpty();
        _asksEnded.Should().Equal((2u, FinderCode.TimedOut));
        _finder.ListingOf(1).Should().Be(number); // asks that nobody answers do not end the listing
    }

    [Fact]
    public void AListing_EndsAtThirtyMinutes_AndWhatIsAskedOfItIsGoneNotInvented()
    {
        Add(1);
        Add(2);
        var number = List(1);
        for (var i = 0; i < 1799; i++) Seconds(1); // no ask is open: nothing else ends it
        _finder.ListingOf(1).Should().Be(number);
        Seconds(2);
        _finder.ListingOf(1).Should().Be(0u);

        var late = _finder.AskToJoin(Me(2), number);
        late.Code.Should().Be(FinderCode.Gone);
        late.CountsAsAbuse.Should().BeFalse(); // an honest late click
        Seconds(60);
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.NotFound); // a minute later it is an invented number
    }

    [Fact]
    public void TooManyAsksUnansweredNeitherEndTheListingNorGrowItsList()
    {
        Add(1);
        var number = List(1);
        for (uint i = 0; i < 20; i++)
        {
            Add(10 + i);
            _finder.AskToJoin(Me(10 + i), number);
        }

        _finder.AsksOf(1).Should().HaveCount(PartyFinder.MaxAsksPerListing);
        _finder.ListingOf(1).Should().Be(number);
        _finder.AskToJoin(Me(29), number).Code.Should().Be(FinderCode.TryLater);
    }

    [Theory]
    [InlineData("leaves")]
    [InlineData("joins another")]
    [InlineData("blocks")]
    [InlineData("copy")]
    [InlineData("away")]
    public void AListing_EndsWhenTheLeaderLeaves_JoinsAnother_Blocks_GoesIntoACopy_OrIsAwayForSixtySeconds(string how)
    {
        Add(1);
        Add(2);
        Add(3);
        Add(4);
        var number = List(1);
        if (how == "leaves") _parties.Join(1, "P1", 2, "P2", out _);
        if (how == "joins another") _parties.Join(3, "P3", 4, "P4", out _);
        Seconds(1);
        if (how == "leaves") _parties.RemoveMember(_parties.GetPartyByMemberId(1)!, 1);
        if (how == "joins another") _parties.Join(3, "P3", 1, "P1", out _);
        if (how == "blocks") Change(1, p => p with { RefusesParty = true });
        if (how == "copy") Change(1, p => p with { InPlace = true });
        if (how == "away") _players[1] = null;
        if (how == "away")
        {
            Seconds(1); // seen away now
            Seconds(58);
            _finder.ListingOf(1).Should().Be(number);
            Seconds(2);
        }
        else
        {
            Seconds(1);
        }

        _finder.ListingOf(1).Should().Be(0u);
    }

    [Fact]
    public void AMapChangeOfTheLeader_KeepsTheListing_AndTheListingIsNotShownMeanwhile()
    {
        Add(1);
        Add(2);
        var number = List(1);
        _players[1] = null;
        Seconds(30);
        _finder.Parties(Me(2), 0).Should().BeEmpty();
        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.NotFound);
        Add(1);
        Seconds(1);
        _finder.Parties(Me(2), 0).Should().ContainSingle();
    }

    // ---- the members ------------------------------------------------------------------------------------------

    [Fact]
    public void Members_OfflineAreANumber_HiddenByASkillCountAsOffline_AHiddenNameShowsClassAndLevel_TheirLineComesBack()
    {
        Add(1);
        Add(2, level: 41);
        Add(3, level: 42);
        Add(4, level: 43);
        Add(5);
        _parties.Join(1, "P1", 2, "P2", out _);
        _parties.Join(1, "P1", 3, "P3", out _);
        _parties.Join(1, "P1", 4, "P4", out _);
        _players[2] = null; // offline
        Change(3, p => p with { Visible = false }); // hidden by a skill or by the staff: the same
        var number = List(1);

        var view = _finder.Parties(Me(5), 0).Single();
        view.Number.Should().Be(number);
        view.Offline.Should().Be(2);
        view.Members.Should().HaveCount(2);
        view.Members[0].Should().Be(new MemberView("P1", 1, 40)); // the leader first, with his name
        view.Members[1].Name.Should().Be("P4"); // told as the party was listed

        _finder.HideName(4, hide: true).Code.Should().Be(FinderCode.Ok);
        _finder.Parties(Me(5), 0).Single().Members[1].Should().Be(new MemberView(null, 1, 43));
        _finder.HideName(1, hide: true).Code.Should().Be(FinderCode.NotListed); // the leader cannot: it is his listing

        Add(2, level: 41); // he comes back
        Seconds(1);
        _finder.Parties(Me(5), 0).Single().Offline.Should().Be(1);
        _finder.Parties(Me(5), 0).Single().Members.Should().HaveCount(3);
        _finder.HideName(4, hide: false);
        _finder.Parties(Me(5), 0).Single().Members.Select(m => m.Name).Should().Contain("P4");
    }

    [Fact]
    public void AMemberWhoWasNotToldYet_HasNoNameInTheList_AndEachMemberIsToldAtMostOnceAMinute()
    {
        Add(1);
        Add(2);
        Add(3);
        _parties.Join(1, "P1", 2, "P2", out _);
        _finder.List(Me(1), 0);
        _told.Select(t => t.Pid).Should().BeEquivalentTo([1u, 2u]);
        _told.Clear();

        // on and off: the line of each member is one a minute, and what happened in between comes with the next as it is then
        for (var i = 0; i < 20; i++)
        {
            Seconds(30);
            if (_finder.ListingOf(1) != 0) _finder.Stop(1);
            else _finder.List(Me(1), 0);
        }

        _told.Where(t => t.Pid == 2).Should().HaveCountLessThanOrEqualTo(10);
        _told.Where(t => t.Pid == 2).Count().Should().BeGreaterThan(3);

        // a third joins a listed party: he is told, and until then he has no name in the list
        Add(4);
        if (_finder.ListingOf(1) == 0)
        {
            Seconds(31);
            _finder.List(Me(1), 0);
        }

        Seconds(61);
        _told.Clear();
        var number = _finder.ListingOf(1);
        var ask = _finder.AskToJoin(Me(4), number);
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.Ok);
        _told.Should().ContainSingle(t => t.Pid == 4 && t.Note.Kind == FinderNoteKind.Listed);
    }

    [Fact]
    public void AnAskThatComesLapsesOrIsTakenBack_IsPushedToTheLeaderAndTheAsker_JoinedAndOnlyOnChange()
    {
        Add(1);
        Add(2);
        Add(3);
        var number = List(1);
        Seconds(1);
        _pushedMine.Clear();

        _finder.AskToJoin(Me(2), number).Code.Should().Be(FinderCode.Ok);
        _finder.AskToJoin(Me(3), number).Code.Should().Be(FinderCode.Ok);
        Seconds(0.1); // both came in one tick: one push to the leader, with both
        _pushedMine.Where(p => p.Pid == 1).Should().ContainSingle().Which.Mine.Lines.Count(l => l.Kind == 2).Should().Be(2);
        _pushedMine.Where(p => p.Pid == 2).Should().ContainSingle().Which.Mine.OwnAsk.Should().Be(number);

        Seconds(0.1); // nothing changed since: nothing is sent
        _pushedMine.Should().HaveCount(3);

        Seconds(AskLifeSeconds); // both lapse: the leader reads none, the askers their own gone
        Seconds(1);
        Seconds(1);
        _pushedMine.Where(p => p.Pid == 1).Last().Mine.Lines.Count(l => l.Kind == 2).Should().Be(0);
        _pushedMine.Where(p => p.Pid == 2).Last().Mine.OwnAsk.Should().Be(0);
        _pushedMine.Where(p => p.Pid == 3).Last().Mine.OwnAsk.Should().Be(0);
    }

    private static double AskLifeSeconds => PartyFinder.AskLife.TotalSeconds + 2;

    [Fact]
    public void ADungeonTarget_CarriesItsNameInBothLanguages_ForTheLineOfTheChat()
    {
        var files = new[] { Pallasite.Game.Dungeons.DungeonFile.Parse("a.json", """
            { "id": "monkeys_easy", "map": "test_map", "name": { "pt": "Os Macacos", "en": "The Monkeys" },
              "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 5, "y": 5 },
              "exit": { "map": "test_map", "x": 6, "y": 6 }, "timeLimitSeconds": 600 }
            """) };

        var target = FinderCatalogue.Dungeons(files).Single();

        target.NameIn(Pallasite.API.Language.Pt).Should().Be("Os Macacos");
        target.NameIn(Pallasite.API.Language.En).Should().Be("The Monkeys");
        target.Name.Should().NotContain("monkeys_easy");
    }

    [Fact]
    public void WhenAListingEnds_EachMemberIsToldOnce()
    {
        Add(1);
        Add(2);
        _parties.Join(1, "P1", 2, "P2", out _);
        _finder.List(Me(1), 0);
        _told.Clear();
        Seconds(61); // the first lines are a minute old
        _finder.Stop(1);
        Seconds(1);
        _told.Where(t => t.Note.Kind == FinderNoteKind.Ended).Select(t => t.Pid).Should().BeEquivalentTo([1u, 2u]);
    }

    // ---- wars -------------------------------------------------------------------------------------------------

    [Fact]
    public void AWar_HidesTheListingOfABossFromTheEnemyGuild_WithItsAsk_AndLetsItComeBack_ButNotADungeons()
    {
        Add(1, guild: 10);
        Add(2, guild: 20);
        Add(3, guild: 30);
        var boss = List(1);
        _finder.Parties(Me(2), 0).Should().ContainSingle();

        var ask = _finder.AskToJoin(Me(2), boss);
        ask.Code.Should().Be(FinderCode.Ok);
        _enemies[20] = [10];
        _enemies[10] = [20];
        _finder.Parties(Me(2), 0).Should().BeEmpty();
        _finder.Parties(Me(3), 0).Should().ContainSingle(); // not at war
        _finder.AskToJoin(Me(2), boss).Code.Should().Be(FinderCode.NotFound);
        Seconds(1);
        _finder.AsksOf(1).Should().BeEmpty();
        _asksEnded.Should().Contain((2u, FinderCode.Gone));

        _enemies.Clear();
        _finder.Parties(Me(2), 0).Should().ContainSingle();
        _finder.AskToJoin(Me(2), boss).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void AWar_DoesNotHideADungeon_BecauseTheCopyIsClosed()
    {
        Add(1, guild: 10, level: 35);
        Add(2, guild: 20, level: 35);
        var dungeon = List(1, 1);
        _enemies[20] = [10];
        _finder.Parties(Me(2), 1).Should().ContainSingle();
        _finder.AskToJoin(Me(2), dungeon).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void TheReadyPages_AreOneForEachKingdomAndTarget_WhateverTheEnemyGuildsOfWhoLooks()
    {
        Add(1, guild: 10);
        List(1);
        for (uint guild = 100; guild < 400; guild++)
        {
            _enemies[guild] = [guild + 1000, 10];
            var viewer = Add(guild, guild: guild);
            _finder.Parties(viewer, 0);
        }

        _finder.Sizes.Pages.Should().Be(1);
        _finder.Parties(Me(100), 0).Should().BeEmpty();
        _finder.Parties(Add(5000), 0).Should().ContainSingle();
    }

    // ---- the limits and the tables ----------------------------------------------------------------------------

    [Fact]
    public void ALoadMakesTheCatalogue_OnlyWhenOn_AndNothingIsAskedBefore()
    {
        var asked = 0;
        var host = new FinderHost
        {
            Find = _ => null, EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Tell = (_, _) => { }, Targets = () => { asked++; return [Boss]; }, Drops = (_, _) => [], Item = _ => null,
        };
        var off = new PartyFinder(_time, _parties, host, new PartyFinderOptions(), numbers: () => 1);
        off.Load();
        asked.Should().Be(0);
        var on = new PartyFinder(_time, _parties, host, _options, numbers: () => 1);
        on.List(Add(1), 0).Code.Should().Be(FinderCode.NoTarget); // not loaded: no target
        on.Load();
        asked.Should().Be(1);
        on.List(Me(1), 0).Code.Should().Be(FinderCode.Ok);
        on.List(Me(1), 0);
        asked.Should().Be(1);
    }

    [Fact]
    public void TheCatalogueIsKept_AskingForTheTargetsOrThePartiesNeverBuildsItAgain()
    {
        var asked = 0;
        var host = new FinderHost
        {
            Find = _ => null, EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Tell = (_, _) => { }, Targets = () => { asked++; return [Boss]; }, Drops = (_, _) => [], Item = _ => null,
        };
        var finder = new PartyFinder(_time, _parties, host, _options, numbers: () => 1);
        finder.Load();

        for (var i = 0; i < 10; i++)
        {
            finder.Targets.Should().ContainSingle();
            finder.Parties(Add(1), 0);
        }

        asked.Should().Be(1, "the window asks every few seconds: the catalogue is the one Load kept");
    }

    /// <summary>A clock whose wall time can jump without the monotonic one moving (a person sets the date, a time sync steps it)</summary>
    private sealed class JumpingClock : TimeProvider
    {
        private long _ticks;
        private TimeSpan _wall;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) + TimeSpan.FromTicks(_ticks) + _wall;
        public void Advance(TimeSpan span) => _ticks += span.Ticks;
        public void Jump(TimeSpan span) => _wall += span;
    }

    [Fact]
    public void AChangeOfTheWallClock_MovesNoLifetimeAndNoLimit()
    {
        var clock = new JumpingClock();
        var host = new FinderHost
        {
            Find = pid => _players.GetValueOrDefault(pid), EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Targets = () => [Boss], Tell = (_, _) => { }, Drops = (_, _) => [], Item = _ => null,
        };
        var finder = new PartyFinder(clock, _parties, host, _options, numbers: () => _next++);
        finder.Load();
        Add(1);
        Add(2);
        var number = finder.List(Me(1), 0).Number;
        var ask = finder.AskToJoin(Me(2), number);
        clock.Jump(TimeSpan.FromHours(5)); // the wall clock jumps forward
        finder.Update();
        finder.ListingOf(1).Should().Be(number);
        finder.AsksOf(1).Should().ContainSingle(a => a.Number == ask.Number);
        clock.Jump(TimeSpan.FromDays(-3)); // and back
        finder.Update();
        finder.ListingOf(1).Should().Be(number);
        finder.Stop(1);
        clock.Jump(TimeSpan.FromHours(1));
        finder.List(Me(1), 0).Code.Should().Be(FinderCode.ListWait); // the 30 seconds are not over
        clock.Advance(TimeSpan.FromSeconds(31));
        finder.List(Me(1), 0).Code.Should().Be(FinderCode.Ok);
        clock.Advance(TimeSpan.FromSeconds(61)); // the monotonic time ends the ask of 60 seconds
        finder.Update();
        finder.AsksOf(1).Should().BeEmpty();
    }

    [Fact]
    public void TheWindowMayAskSixtyTimesAMinute_ForEachAccount()
    {
        Add(1);
        for (var i = 0; i < PartyFinder.GetsPerWindow; i++) _finder.AllowGet(Me(1).Account).Should().BeTrue();
        _finder.AllowGet(Me(1).Account).Should().BeFalse();
        Seconds(61);
        _finder.AllowGet(Me(1).Account).Should().BeTrue();
    }

    [Fact]
    public void NumbersAreAsTheGeneratorGives_NeverReused_AndNeverZero()
    {
        var numbers = new Queue<uint>([0, 5, 5, 6]);
        var finder = new PartyFinder(_time, _parties, new FinderHost
        {
            Find = pid => _players.GetValueOrDefault(pid), EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Targets = () => [Boss], Tell = (_, _) => { }, Drops = (_, _) => [], Item = _ => null,
        }, _options, numbers: () => numbers.Dequeue());
        finder.Load();
        Add(1);
        Add(2);
        finder.List(Me(1), 0).Number.Should().Be(5u); // 0 is no number
        finder.AskToJoin(Me(2), 5).Number.Should().Be(6u); // 5 is taken
    }

    [Fact]
    public void WhenTheListingsAreFull_ItIsTryAgainLater_AndNothingThatRunsIsThrownAway()
    {
        for (uint i = 1; i <= PartyFinder.MaxListings; i++)
        {
            Add(i);
            _finder.List(Me(i), 0).Code.Should().Be(FinderCode.Ok);
        }

        Add(PartyFinder.MaxListings + 1);
        _finder.List(Me(PartyFinder.MaxListings + 1), 0).Code.Should().Be(FinderCode.TryLater);
        _finder.Listings.Should().Be(PartyFinder.MaxListings);
        _finder.Stop(1);
        _finder.List(Me(PartyFinder.MaxListings + 1), 0).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void ADayOfListingsAndAsks_LeavesNoTableBehind()
    {
        Add(1);
        Add(2);
        for (var minute = 0; minute < 24 * 60; minute++)
        {
            if (_finder.ListingOf(1) == 0) _finder.List(Me(1), 0);
            _finder.AskToJoin(Me(2), _finder.ListingOf(1));
            Seconds(60);
        }

        _finder.Stop(1);
        Seconds(301);
        Seconds(61);
        _finder.Sizes.Should().Be((0, 0, 0, 0, 0, 0, 0)); // what ended is removed once a minute
    }

    [Fact]
    public void OneLiveListingForEachAccount_WhateverTheCharacterOrTheParty()
    {
        Add(1);
        _players[2] = new FinderPlayer(2, Me(1).Account, "Other character", 1, 40, EEmpire.CHUNJO, null, true, false, false, false, null); // the same account
        Add(3);
        var number = List(1);
        _finder.List(Me(2), 0).Code.Should().Be(FinderCode.AlreadyListed);
        _finder.List(Me(2), 1).Code.Should().Be(FinderCode.AlreadyListed);
        _finder.List(Me(3), 0).Code.Should().Be(FinderCode.Ok); // another account
        _finder.Stop(1);
        Seconds(31);
        _finder.List(Me(2), 0).Code.Should().Be(FinderCode.Ok);
        _finder.ListingOf(2).Should().NotBe(number);
    }

    [Fact]
    public void AFullTablePurgesAtMostOnceASecond()
    {
        for (uint i = 0; i < PartyFinder.MaxAccounts; i++) _finder.AllowGet(new Guid((int)i + 1, 0, 0, new byte[8])).Should().BeTrue();
        _finder.Sizes.Accounts.Should().Be(PartyFinder.MaxAccounts);
        for (uint i = 0; i < 1_000; i++) _finder.AllowGet(new Guid(100_000 + (int)i, 0, 0, new byte[8])).Should().BeFalse(); // full, and every entry is live
        _finder.FullPurges.Should().Be(1);
        _time.Advance(TimeSpan.FromSeconds(1));
        _finder.AllowGet(new Guid(200_000, 0, 0, new byte[8])).Should().BeFalse();
        _finder.FullPurges.Should().Be(2);
        _time.Advance(TimeSpan.FromSeconds(61)); // now they are idle and the next purge makes room
        _finder.AllowGet(new Guid(200_001, 0, 0, new byte[8])).Should().BeTrue();
    }

    [Fact]
    public void ATargetWithNoListing_HasNoPage_AndAMemberWhoLeavesLosesHisHiddenNameAndHisLine()
    {
        Add(1);
        Add(2);
        Add(3);
        Add(4);
        _finder.Parties(Me(2), 0).Should().BeEmpty();
        _finder.Sizes.Pages.Should().Be(0);
        _parties.Join(1, "P1", 3, "P3", out _);
        _parties.Join(1, "P1", 4, "P4", out _);
        List(1);
        _finder.HideName(3, hide: true);
        _parties.RemoveMember(_parties.GetPartyByMemberId(1)!, 3);
        Seconds(1);
        _parties.Join(1, "P1", 3, "P3", out _); // back in the party: a new member
        Seconds(1);
        _finder.Parties(Me(2), 0).Single().Members.Select(m => m.Name).Should().Equal("P1", "P4", null); // a new member: no name until his line is told (once a minute)
        Seconds(61);
        _finder.Parties(Me(2), 0).Single().Members.Select(m => m.Name).Should().Equal("P1", "P4", "P3"); // told, and not hidden any more
        _finder.Stop(1);
        _finder.Parties(Me(2), 0).Should().BeEmpty();
        _finder.Sizes.Pages.Should().Be(0);
    }

    [Fact]
    public void AFullSecondWithTwoHundredListingsOfEight_IsSlicedOverTheTicks_AndAllocatesNothingToSpeakOf()
    {
        uint pid = 1;
        for (var l = 0; l < 200; l++)
        {
            var leader = pid++;
            Add(leader);
            var number = List(leader);
            for (var m = 1; m < 8; m++)
            {
                Add(pid);
                Join(leader, number, pid++);
            }
        }

        _finder.Sizes.Listings.Should().Be(200);

        // the first round makes the buffers; the second is the one that counts
        Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var ticks = Round();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        ticks.Should().Be(200 / PartyFinder.PerTick, "a slice of each tick looks at PerTick listings, so none of them takes the whole second");
        _finder.Listings.Should().Be(200);
        bytes.Should().BeLessThan(2_000, "a look makes no list, sort or array when nothing changed (1,600 members)");

        int Round()
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            var n = 0;
            do
            {
                _finder.Update();
                n++;
            }
            while (_finder.InRound);
            return n;
        }
    }

    // ---- PF-06: attempts that need only the code of the server ------------------------------------------------

    /// <summary>Another character of the same account</summary>
    private void Same(uint pid, uint like) => _players[pid] = Me(like) with { Pid = pid, Name = "P" + pid };

    private PartyFinder RealNumbers()
    {
        var host = new FinderHost
        {
            Find = pid => _players.GetValueOrDefault(pid), EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Targets = () => [Boss, Dungeon],
            Tell = (_, _) => { }, Drops = (_, _) => [], Item = _ => null,
        };
        var finder = new PartyFinder(_time, _parties, host, _options); // the generator of the server
        finder.Load();
        return finder;
    }

    [Fact]
    public void EveryStateThatRefuses_RefusesListingAndAsking_AndNothingIsKept()
    {
        Add(1);
        Add(2);
        var number = List(1);
        Add(3);
        foreach (var reason in Enum.GetValues<Reason>().Where(r => r != Reason.Gone))
        {
            Change(3, p => p with { Busy = reason });
            _finder.List(Me(3), 0).Code.Should().Be(FinderCode.Busy, reason.ToString());
            _finder.AskToJoin(Me(3), number).Code.Should().Be(FinderCode.Busy, reason.ToString());
        }

        _finder.Sizes.Listings.Should().Be(1);
        _finder.Sizes.Asks.Should().Be(0);
    }

    [Fact]
    public void ANewLoginOrAnotherCharacter_KeepsTheListWait_TheOpenAsk_AndTheWaitBetweenTwoAccounts_UntilTheirTimeIsOver()
    {
        Add(1);
        Same(2, 1);
        Add(3);
        Add(10);
        Same(11, 10);
        List(1);
        _finder.Stop(1);
        _finder.List(Me(2), 0).Code.Should().Be(FinderCode.ListWait); // the wait is the account's, not the character's
        Seconds(31);
        var two = List(2);
        var three = List(3);
        var open = _finder.AskToJoin(Me(10), three);
        open.Code.Should().Be(FinderCode.Ok);
        _finder.AskToJoin(Me(11), two).Code.Should().Be(FinderCode.AskOpen); // one open ask for each account
        _finder.Refuse(3, open.Number);
        _finder.AskToJoin(Me(11), three).Code.Should().Be(FinderCode.PairWait); // the pair of accounts, whatever the characters
        Seconds(301);
        _finder.AskToJoin(Me(11), three).Code.Should().Be(FinderCode.Ok);
    }

    [Fact]
    public void WhenTheTableOfAccountsIsFull_TheAnswerIsNo_AndAfterTheirTimeThereIsRoom()
    {
        Guid Account(int i) => new(i + 1, 0, 0, new byte[8]);
        for (var i = 0; i < PartyFinder.MaxAccounts; i++) _finder.AllowGet(Account(i)).Should().BeTrue();
        _finder.AllowGet(Account(PartyFinder.MaxAccounts)).Should().BeFalse();
        _finder.Sizes.Accounts.Should().Be(PartyFinder.MaxAccounts);
        _time.Advance(TimeSpan.FromMinutes(2));
        _finder.AllowGet(Account(PartyFinder.MaxAccounts)).Should().BeTrue();
    }

    [Fact]
    public void ThousandNumbersOfTheRealGenerator_AreNeverRepeated_AndHaveNoOrder_InTwoKingdoms()
    {
        var finder = RealNumbers();
        var numbers = new List<uint>();
        for (uint i = 1; i <= PartyFinder.MaxListings; i++)
        {
            Add(i, empire: i % 2 == 0 ? EEmpire.SHINSOO : EEmpire.CHUNJO);
            var made = finder.List(Me(i), 0);
            made.Code.Should().Be(FinderCode.Ok);
            numbers.Add(made.Number);
        }

        numbers.Should().OnlyHaveUniqueItems().And.NotContain(0u);
        numbers.Should().NotBeInAscendingOrder().And.NotBeInDescendingOrder();
        numbers.Order().Zip(numbers.Order().Skip(1), (a, b) => b - a).Count(gap => gap == 1).Should().BeLessThan(5); // no count to read from them
    }

    [Fact]
    public void AListingOnAndOffForTenMinutes_TellsEachMemberAtMostTenTimes()
    {
        Add(1);
        Add(2);
        Join(1, List(1), 2);
        _finder.Stop(1);
        _told.Clear();
        for (var seconds = 0; seconds < 600; seconds += 32)
        {
            Seconds(31);
            List(1);
            Seconds(1);
            _finder.Stop(1);
        }

        _told.Count(t => t.Pid == 2).Should().BeLessThanOrEqualTo(10);
        _told.Count(t => t.Pid == 1).Should().BeLessThanOrEqualTo(10);
    }

    [Fact]
    public void ThePageAskedByTwoHundredWindowsWithoutAChange_IsBuiltOnce_AndMakesNoAllocation()
    {
        Add(1);
        List(1);
        for (uint v = 100; v < 300; v++) Add(v);
        var page = _finder.Parties(Me(100), 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var same = 0;
        for (uint v = 101; v < 300; v++)
            if (ReferenceEquals(_finder.Parties(Me(v), 0), page)) same++;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        same.Should().Be(199);
        bytes.Should().BeLessThan(1_000);
    }

    [Fact]
    public void ALateClickOnAnAskThatEnded_IsGoneForAMinute_ForAcceptRefuseAndWithdraw_AndNeverAbuse()
    {
        Add(1);
        Add(2);
        var number = List(1);
        var ask = _finder.AskToJoin(Me(2), number);
        _finder.Withdraw(Me(2).Account).Ok.Should().BeTrue();

        foreach (var late in new[] { _finder.Accept(Me(1), ask.Number), _finder.Refuse(1, ask.Number), _finder.Withdraw(Me(2).Account) })
        {
            late.Code.Should().Be(FinderCode.Gone);
            late.CountsAsAbuse.Should().BeFalse();
        }

        _finder.Stop(1);
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.Gone); // the listing ended too: still the ask that was asked about
        Seconds(61);
        _finder.Refuse(1, ask.Number).CountsAsAbuse.Should().BeFalse(); // no listing: not listed
        List(1);
        _finder.Accept(Me(1), ask.Number).Code.Should().Be(FinderCode.NotFound); // after a minute the number is one that never was
        _finder.Withdraw(Me(2).Account).Code.Should().Be(FinderCode.NotFound);
    }
}
