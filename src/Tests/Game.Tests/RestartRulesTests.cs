using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Matches;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The restart of a dead player: the wait after the death (Game:Restart, the original's 10 s here and 7 s in town),
/// refused with the seconds left; the rule a copy or a war decides instead; the town of a copy is its exit.
/// </summary>
public sealed class RestartRulesTests : IDisposable
{
    private TickWorld _tick = new(0, 0);
    private uint _nextId = 900;

    public void Dispose() => _tick.Dispose();

    private (PlayerEntity Player, FakeConnection Connection) NewDeadPlayer(bool dead = true, PvpManager? pvp = null,
        EEmpire empire = EEmpire.SHINSOO)
    {
        var data = new PlayerData
        {
            Id = _nextId++, Name = $"R{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000,
            Empire = empire,
        };
        var connection = new FakeConnection(_tick.Get<IServerBase>()) { Packets = [] };
        object[] args = pvp is null ? [_tick.World, data, connection] : [_tick.World, data, connection, pvp];
#pragma warning disable CA2000 // the world owns it
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), args);
#pragma warning restore CA2000
        connection.Player = player;
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        if (dead) player.Die();
        return (player, connection);
    }

    private static string? LastText(FakeConnection connection) =>
        connection.Packets!.OfType<ChatOutcoming>().LastOrDefault()?.Message;

    /// <summary>In a match the restart is refused before any other rule: the match's text, not the wait's, and not after the wait</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InAMatch_TheRestartIsRefused_WithTheMatchsText(bool town)
    {
        var (player, connection) = NewDeadPlayer();
        _tick.Get<MatchRegistry>().Add(new Match(1, [player.Player.Id], [999]) { State = MatchState.Round }).Should().BeTrue();

        player.Respawn(town);
        player.Dead.Should().BeTrue();
        LastText(connection).Should().Contain("restart during an arena match");

        _tick.Tick(11_000); // past both waits
        player.Respawn(town);
        player.Dead.Should().BeTrue("the dead lie there until the round ends");
        LastText(connection).Should().Contain("restart during an arena match");
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 7)]
    public void TheRestart_WaitsAfterTheDeath_AndSaysHowLong(bool town, int seconds)
    {
        var (player, connection) = NewDeadPlayer();
        _tick.Tick(1_000);

        player.Respawn(town);

        player.Dead.Should().BeTrue("too soon");
        LastText(connection).Should().Contain($"{seconds - 1} seconds left");

        _tick.Tick((seconds - 1) * 1_000 - 10);
        player.Respawn(town);
        player.Dead.Should().BeTrue("10 ms short");
        LastText(connection).Should().Contain("1 seconds left", "the seconds are rounded up");

        _tick.Tick(20);
        player.Respawn(town);
        player.Dead.Should().BeFalse();
    }

    [Fact]
    public void TheWaits_AreOptions()
    {
        _tick.Dispose();
        _tick = new TickWorld(0, 0, settings: new Dictionary<string, string?>
        {
            ["Game:Restart:HereSeconds"] = "0", ["Game:Restart:TownSeconds"] = "30",
        });
        var (here, _) = NewDeadPlayer();
        var (town, _) = NewDeadPlayer();

        here.Respawn(false);
        town.Respawn(true);

        here.Dead.Should().BeFalse("no wait to restart here");
        town.Dead.Should().BeTrue("30 s for the town");
    }

    [Fact]
    public void ACopy_DecidesItsOwnRestart_NoneHere_AndALongerWait()
    {
        var (player, connection) = NewDeadPlayer(dead: false);
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        player.CopyPlace!.Restart = new RestartRule(TimeSpan.Zero, TimeSpan.FromSeconds(20), HereAllowed: false);
        player.Die(); // the rule is the copy's from the death on

        _tick.Tick(10_000);
        player.Respawn(true);
        player.Dead.Should().BeTrue("the copy's 20 s");
        LastText(connection).Should().Contain("10 seconds left");

        _tick.Tick(20_000);
        player.Respawn(false);
        player.Dead.Should().BeTrue();
        LastText(connection).Should().ContainEquivalentOf("restart in the city");
        player.Respawn(true);
        player.Dead.Should().BeFalse();
    }

    [Fact]
    public void ACopy_CanPutTheRestartHere_AtAPointOfItsOwn()
    {
        var (player, _) = NewDeadPlayer(dead: false);
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        player.CopyPlace!.Restart = new RestartRule(TimeSpan.Zero, TimeSpan.Zero, Here: (41_000, 42_000));
        player.Die();

        player.Respawn(false);

        player.Dead.Should().BeFalse();
        (player.PositionX, player.PositionY).Should().Be((41_000, 42_000), "the start of the floor, say");
    }

    private static int OwnShows(PlayerEntity player, FakeConnection connection) =>
        connection.Packets!.OfType<SpawnCharacter>().Count(p => p.Vid == player.Vid);

    /// <summary>He is shown to himself once at a restart, where he stands up and after he is up, and not once more by the placement</summary>
    [Theory]
    [InlineData("town")]
    [InlineData("floor")]
    [InlineData("round")]
    public void StandingUp_ShowsThePlayerOnce_WhereHeStands(string how)
    {
        var (player, connection) = NewDeadPlayer(dead: false);
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        player.CopyPlace!.Restart = how == "town"
            ? new RestartRule(TimeSpan.Zero, TimeSpan.Zero, Town: (41_000, 42_000))
            : new RestartRule(TimeSpan.Zero, TimeSpan.Zero, Here: (41_000, 42_000));
        player.Die();
        _tick.Tick();
        connection.Packets!.Clear();

        if (how == "round") player.StandForRound(41_000, 42_000);
        else player.Respawn(how == "town");

        player.Dead.Should().BeFalse();
        (player.PositionX, player.PositionY).Should().Be((41_000, 42_000));
        OwnShows(player, connection).Should().Be(1);
    }

    [Fact]
    public void RestartingInTown_OutOfACopy_GoesToItsExit()
    {
        var (player, connection) = NewDeadPlayer();
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        _tick.Tick(7_000);

        player.Respawn(true);
        _tick.Tick();

        player.Dead.Should().BeFalse();
        connection.Closed.Should().BeTrue("it leaves for the exit (the warp is refused here, which ends the session)");
    }

    [Fact]
    public void AWar_DecidesItsRestart_ByItsOptions_AndByDefaultChangesNothing()
    {
        var standard = new RestartRule(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(7));

        using var project = War(new GuildOptions());
        using var other = War(new GuildOptions { WarRestartHere = false, WarRestartSeconds = 15, WarRestartFull = false });

        project.Restart(standard).Should().Be(standard with { HereFull = true }, "the owner's rule: here, full, after the usual wait");
        other.Restart(standard).Should()
            .Be(new RestartRule(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15), HereAllowed: false));
    }

    /// <summary>
    /// The owner's rule for the wars: killed by the enemy guild, a restart in place comes back with the whole life and SP
    /// (the maximum without the affects the death took); in town as anyone. The kill scores once, as before.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void KilledInAWar_RestartsHereFull_InTownAsAnyone(bool town, bool full)
    {
        var wars = Substitute.For<IGuildWarRules>();
        wars.AreEnemies(default!, default!).ReturnsForAnyArgs(true);
        wars.Killed(default!, default!).ReturnsForAnyArgs(true);
        wars.Restart(default).ReturnsForAnyArgs(c => c.Arg<RestartRule>() with { HereFull = true });
        var pvp = new PvpManager(_tick.World, _tick.Get<EventSystem>(), _tick.Get<TimeProvider>(), wars);
        var (victim, _) = NewDeadPlayer(dead: false, pvp: pvp);
        var (killer, _) = NewDeadPlayer(dead: false, pvp: pvp);
        var maxHp = victim.GetPoint(EPoint.MAX_HP);
        victim.AddAffect(94, EApplyType.MAX_HP, 1000, 0, 600, 0); // a buff: the death takes it

        victim.Damage(killer, EDamageType.POISON, 1_000_000);
        victim.Dead.Should().BeTrue();
        wars.ReceivedWithAnyArgs(1).Killed(default!, default!);
        _tick.Tick(10_000);
        victim.Respawn(town);

        victim.Dead.Should().BeFalse();
        if (full) (victim.Health, victim.Mana).Should().Be((maxHp, victim.GetPoint(EPoint.MAX_SP)));
        else (victim.Health, victim.Mana).Should().Be((PlayerConstants.RESPAWN_HEALTH, PlayerConstants.RESPAWN_MANA));
        victim.GetPoint(EPoint.MAX_HP).Should().Be(maxHp, "the buff is gone");
    }

    /// <summary>A copy's own rule wins over the war's: a war kill does not lift a dungeon's "no restart here"</summary>
    [Fact]
    public void KilledInAWar_InsideACopy_TheCopysRuleHolds()
    {
        var wars = Substitute.For<IGuildWarRules>();
        wars.AreEnemies(default!, default!).ReturnsForAnyArgs(true);
        wars.Killed(default!, default!).ReturnsForAnyArgs(true);
        wars.Restart(default).ReturnsForAnyArgs(c => c.Arg<RestartRule>() with { HereAllowed = true, HereFull = true });
        var pvp = new PvpManager(_tick.World, _tick.Get<EventSystem>(), _tick.Get<TimeProvider>(), wars);
        var (victim, connection) = NewDeadPlayer(dead: false, pvp: pvp);
        var (killer, _) = NewDeadPlayer(dead: false, pvp: pvp);
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(victim.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        victim.CopyPlace!.Restart = new RestartRule(TimeSpan.Zero, TimeSpan.Zero, HereAllowed: false);

        victim.Damage(killer, EDamageType.POISON, 1_000_000);
        victim.Dead.Should().BeTrue();
        wars.ReceivedWithAnyArgs(1).Killed(default!, default!); // the kill still scores for the war
        victim.Respawn(false);

        victim.Dead.Should().BeTrue("the copy allows no restart here");
        LastText(connection).Should().ContainEquivalentOf("restart in the city");
        wars.DidNotReceiveWithAnyArgs().Restart(default);
    }

    /// <summary>Killed by a monster, or by a player outside a war: the usual restart in place, 50 and 50</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KilledOutsideAWar_RestartsHereAsUsual(bool byAMonster)
    {
        var wars = Substitute.For<IGuildWarRules>(); // no war: AreEnemies and Killed say false
        wars.Restart(default).ReturnsForAnyArgs(c => c.Arg<RestartRule>() with { HereFull = true });
        var pvp = new PvpManager(_tick.World, _tick.Get<EventSystem>(), _tick.Get<TimeProvider>(), wars);
        var (victim, _) = NewDeadPlayer(dead: false, pvp: pvp);
        // a monster's hit is a hit of anything that is not a player; another empire's player may hit outside a war
        var attacker = byAMonster ? Substitute.For<IEntity>() : NewDeadPlayer(dead: false, empire: EEmpire.CHUNJO).Player;

        victim.Damage(attacker, EDamageType.POISON, 1_000_000);
        victim.Dead.Should().BeTrue();
        _tick.Tick(10_000);
        victim.Respawn(false);

        (victim.Health, victim.Mana).Should().Be((PlayerConstants.RESPAWN_HEALTH, PlayerConstants.RESPAWN_MANA));
        wars.DidNotReceiveWithAnyArgs().Restart(default);
    }

    /// <summary>A dead player who does nothing stands up in the town by himself after 180 s, by the same path as the choice</summary>
    [Fact]
    public void ADeadPlayerWhoDoesNothing_IsRestartedInTownAfter180Seconds()
    {
        new RestartOptions().AutoTownSeconds.Should().Be(180);
        var (player, _) = NewDeadPlayer();

        _tick.Tick(179_000);
        player.Dead.Should().BeTrue("179 s is not enough");

        _tick.Tick(2_000);
        player.Dead.Should().BeFalse("the town after 180 s");
    }

    [Fact]
    public void TheRestartByItself_CanBeTurnedOff_AndTheChoiceStillWorks()
    {
        _tick.Dispose();
        _tick = new TickWorld(0, 0, settings: new Dictionary<string, string?> { ["Game:Restart:AutoTownSeconds"] = "0" });
        var (player, _) = NewDeadPlayer();

        _tick.Tick(400_000);
        player.Dead.Should().BeTrue("off: he lies there until he chooses");

        player.Respawn(true);
        player.Dead.Should().BeFalse();
    }

    [Fact]
    public void TheRestartByItself_IsNotForAMatch_NorACopy_NorADeathThatAWarDecided()
    {
        var (inMatch, _) = NewDeadPlayer();
        _tick.Get<MatchRegistry>().Add(new Match(1, [inMatch.Player.Id], [999]) { State = MatchState.Round }).Should().BeTrue();

        var (inCopy, _) = NewDeadPlayer(dead: false);
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(inCopy.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        inCopy.CopyPlace!.Restart = new RestartRule(TimeSpan.Zero, TimeSpan.FromSeconds(20), HereAllowed: false);
        inCopy.Die();

        var (byWar, _) = NewDeadPlayer();
        byWar.Restart = new RestartRule(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), HereFull: true); // what a war decides at the death

        _tick.Tick(400_000);

        inMatch.Dead.Should().BeTrue("the dead of a round lie there until it ends");
        inCopy.Dead.Should().BeTrue("a dungeon or an arena copy has its own rule");
        byWar.Dead.Should().BeTrue("a war decides how its dead come back");
    }

    private static GuildWarManager War(GuildOptions guild) =>
        new(NullLogger<GuildWarManager>.Instance, Substitute.For<ICacheManager>(), Substitute.For<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Guild = guild }), Substitute.For<IWorld>());
}
