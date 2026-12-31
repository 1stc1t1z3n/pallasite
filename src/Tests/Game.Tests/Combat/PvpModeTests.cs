using AwesomeAssertions;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The PvP modes, the mark and the protection of the low levels (docs/design/combat/pvp-modes.md)</summary>
public sealed class PvpModeTests : IDisposable
{
    private TickWorld _world = null!;
    private PvpManager _pvp = null!;

    private (PlayerEntity A, PlayerEntity B, PlayerEntity C) Start(bool modes = true, EEmpire home = EEmpire.SHINSOO)
    {
        _world = new TickWorld(0, players: 3, firstPlayerId: 1, settings: new Dictionary<string, string?>
        {
            ["Game:Pvp:Modes"] = modes ? "true" : "false",
            ["Game:Pvp:HomeMaps:test_map"] = home.ToString(),
        });
        _pvp = _world.Get<PvpManager>();
        foreach (var player in _world.Players)
        {
            player.Empire = player.Player.Empire = EEmpire.SHINSOO;
            player.SetPoint(EPoint.LEVEL, 50); // the level the way a GM sets it: the mode follows
            player.RollInclusive = (_, max) => max; // a murder is never spared
        }

        foreach (var connection in _world.Connections) connection.Packets = [];
        return (_world.Players[0], _world.Players[1], _world.Players[2]);
    }

    public void Dispose() => _world?.Dispose();

    /// <summary>A hit that lands, through the one place that marks: true when it was accepted</summary>
    private static bool Hit(PlayerEntity attacker, PlayerEntity victim) => victim.Damage(attacker, EDamageType.NORMAL, 1) >= 0;

    [Fact]
    public void OnlyAnAcceptedHit_Marks_NotTheQuestion()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);

        _pvp.CanAttack(a, b).Should().BeTrue(); // the knockback's check asks this
        a.CanHurt(b).Should().BeTrue(); // the targets of a skill
        a.Marked.Should().BeFalse();

        Hit(a, b).Should().BeTrue();
        a.Marked.Should().BeTrue();
    }

    [Fact]
    public void ARefusedHit_DoesNotMark()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        b.SetPoint(EPoint.LEVEL, 10); // protected at home

        Hit(a, b).Should().BeFalse();
        a.CanHurt(b).Should().BeFalse();
        a.Marked.Should().BeFalse();
    }

    [Fact]
    public void Off_TheModesCannotBeChosen_AndOneKingdomHitsOnlyInADuel()
    {
        var (a, b, _) = Start(modes: false);

        a.ChoosePvpMode((int)EPvpMode.FREE).Should().BeFalse();

        a.PvpMode.Should().Be(EPvpMode.PEACEFUL);
        _pvp.CanAttack(a, b).Should().BeFalse();
        b.Empire = b.Player.Empire = EEmpire.JINNO;
        _pvp.CanAttack(a, b).Should().BeTrue();
    }

    [Fact]
    public void Peaceful_HitsNobodyOfItsKingdom()
    {
        var (a, b, _) = Start();

        _pvp.CanAttack(a, b).Should().BeFalse();
        a.Marked.Should().BeFalse();
    }

    [Fact]
    public void Free_HitsAPeacefulOne_AndIsMarked_ThenAThirdHitsIt_AndItsDeathCostsNothing()
    {
        var (a, b, c) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE).Should().BeTrue();

        Hit(a, b).Should().BeTrue();

        a.Marked.Should().BeTrue();
        _world.Connections[1].Packets!.OfType<CharacterUpdate>()
            .Should().Contain(u => u.Vid == a.Vid && u.State == ESpawnStateFlags.HOSTILE_PV_P && u.PvpMode == EPvpMode.FREE);
        Hit(c, a).Should().BeTrue(); // c is peaceful
        c.Marked.Should().BeFalse();

        a.Health = 1;
        a.Damage(c, EDamageType.NORMAL, 100);

        a.Dead.Should().BeTrue();
        c.Alignment.Should().Be(0);
        a.Marked.Should().BeFalse(); // death clears it
    }

    [Fact]
    public void Free_TheGoodHittingTheBad_IsNotMarked()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        b.AddAlignment(-1000);

        Hit(a, b).Should().BeTrue();

        a.Marked.Should().BeFalse();
    }

    [Fact]
    public void Free_NeverItsParty()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        var party = new PartyData { LeaderId = a.Player.Id, Members = [new PartyMember(a.Player.Id, a.Name), new PartyMember(b.Player.Id, b.Name)] };
        a.SetParty(party);
        b.SetParty(party);

        _pvp.CanAttack(a, b).Should().BeFalse();
        a.Marked.Should().BeFalse();
    }

    [Fact]
    public void Revenge_TheGoodHitTheBad_TheBadHitTheGoodAndAreMarked_NotTheOwnGuild()
    {
        var (good, bad, other) = Start();
        bad.AddAlignment(-1000);
        good.ChoosePvpMode((int)EPvpMode.HOSTILE);
        bad.ChoosePvpMode((int)EPvpMode.HOSTILE);

        _pvp.CanAttack(good, other).Should().BeFalse();
        Hit(good, bad).Should().BeTrue();
        good.Marked.Should().BeFalse();
        Hit(bad, other).Should().BeTrue();
        bad.Marked.Should().BeTrue();

        (good.Player.GuildId, other.Player.GuildId) = (7, 7);
        other.AddAlignment(-1000);
        _pvp.CanAttack(good, other).Should().BeFalse();
    }

    [Fact]
    public void Guild_HitsAllButItsGuild_AndWithoutAGuildIsFree()
    {
        var (a, b, c) = Start();
        a.ChoosePvpMode((int)EPvpMode.GUILD);
        a.PvpMode.Should().Be(EPvpMode.FREE);

        (a.Player.GuildId, b.Player.GuildId) = (7, 7);
        a.ChoosePvpMode((int)EPvpMode.GUILD);

        a.PvpMode.Should().Be(EPvpMode.GUILD);
        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.CanAttack(a, c).Should().BeTrue();

        a.Player.GuildId = null; // left it: peaceful, not free (the refresh of his guild works the mode out again)
        a.RefreshPvpMode();
        a.PvpMode.Should().Be(EPvpMode.PEACEFUL);
        _pvp.CanAttack(a, c).Should().BeFalse();
    }

    [Fact]
    public void BelowTheLevel_TheModeIsProtected_AndCannotBeChanged_ItEndsAtTheLevel()
    {
        var (a, _, _) = Start();
        new Pallasite.Game.Extensions.PvpOptions().ProtectBelowLevel.Should().Be(15);
        a.SetPoint(EPoint.LEVEL, 14);

        a.ChoosePvpMode((int)EPvpMode.PEACEFUL).Should().BeFalse(); // not even peaceful: that would end the protection
        a.ChoosePvpMode((int)EPvpMode.FREE).Should().BeFalse();

        a.PvpMode.Should().Be(EPvpMode.PROTECTED);
        a.SetPoint(EPoint.LEVEL, 15);
        a.PvpMode.Should().Be(EPvpMode.PEACEFUL);
        a.ChoosePvpMode((int)EPvpMode.PROTECTED).Should().BeFalse();
        a.ChoosePvpMode(5).Should().BeFalse();
    }

    [Fact]
    public void Protected_OnAMapOfItsKingdom_NobodyHitsIt_NorDoesItHit_ButADuel()
    {
        var (low, free, foreign) = Start();
        low.SetPoint(EPoint.LEVEL, 10);
        free.ChoosePvpMode((int)EPvpMode.FREE);
        foreign.Empire = foreign.Player.Empire = EEmpire.JINNO;

        _pvp.CanAttack(free, low).Should().BeFalse();
        _pvp.CanAttack(foreign, low).Should().BeFalse();
        _pvp.CanAttack(low, foreign).Should().BeFalse();

        _pvp.Request(low, free);
        _pvp.Request(free, low);
        _pvp.CanAttack(free, low).Should().BeTrue();
    }

    [Fact]
    public void Protected_OnAnotherKingdomsMap_IsNotSafe()
    {
        var (low, free, foreign) = Start(home: EEmpire.JINNO);
        low.SetPoint(EPoint.LEVEL, 10);
        free.ChoosePvpMode((int)EPvpMode.FREE);
        foreign.Empire = foreign.Player.Empire = EEmpire.CHUNJO;

        _pvp.CanAttack(foreign, low).Should().BeTrue();
        _pvp.CanAttack(free, low).Should().BeTrue();
    }

    [Fact]
    public void TheMark_IsNotRenewed_AndLapsesAtTheTick_ForAllWhoSeeIt()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        Hit(a, b);
        _world.Tick(20_000);
        Hit(a, b); // 20 s later: the mark runs from the first hit
        _world.Connections[1].Packets!.Clear();

        _world.Tick(10_500);

        a.Marked.Should().BeFalse();
        _world.Connections[1].Packets!.OfType<CharacterUpdate>()
            .Should().Contain(u => u.Vid == a.Vid && u.State == 0);
    }

    [Fact]
    public void ANewViewer_SeesTheModeAndTheMark()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        Hit(a, b);
        var connection = _world.Connections[2];
        connection.Packets!.Clear();

        a.SendCharacter(connection);
        a.SendCharacterAdditional(connection);

        connection.Packets.OfType<SpawnCharacter>().Single().State.Should().Be(ESpawnStateFlags.HOSTILE_PV_P);
        connection.Packets.OfType<CharacterInfo>().Single().PvpMode.Should().Be(EPvpMode.FREE);
    }

    [Fact]
    public void Burning_StopsWhenTheModeNoLongerAllowsTheHit()
    {
        var (a, b, _) = Start();
        a.ChoosePvpMode((int)EPvpMode.FREE);
        b.Health = 10_000;
        b.StartDamageOverTime(EDamageType.FIRE, a, 10, 10, TimeSpan.FromSeconds(1)).Should().BeTrue();
        _world.Tick(1_100);
        var health = b.Health;
        health.Should().BeLessThan(10_000);

        a.ChoosePvpMode((int)EPvpMode.PEACEFUL);
        _world.Tick(3_100);

        b.Health.Should().BeGreaterThanOrEqualTo(health); // the regeneration may add, the fire takes nothing
    }
}
