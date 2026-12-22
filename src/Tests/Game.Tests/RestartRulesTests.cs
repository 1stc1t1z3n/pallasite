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
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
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

    private (PlayerEntity Player, FakeConnection Connection) NewDeadPlayer(bool dead = true)
    {
        var data = new PlayerData
        {
            Id = _nextId++, Name = $"R{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000
        };
        var connection = new FakeConnection(_tick.Get<IServerBase>()) { Packets = [] };
#pragma warning disable CA2000 // the world owns it
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        if (dead) player.Die();
        return (player, connection);
    }

    private static string? LastText(FakeConnection connection) =>
        connection.Packets!.OfType<ChatOutcoming>().LastOrDefault()?.Message;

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
        LastText(connection).Should().Contain("restart in town");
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

        using var today = War(new GuildOptions());
        using var decided = War(new GuildOptions { WarRestartHere = false, WarRestartSeconds = 15 });

        today.Restart(standard).Should().Be(standard, "until the owner decides, the war is as today");
        decided.Restart(standard).Should()
            .Be(new RestartRule(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15), HereAllowed: false));
    }

    private static GuildWarManager War(GuildOptions guild) =>
        new(NullLogger<GuildWarManager>.Instance, Substitute.For<ICacheManager>(), Substitute.For<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Guild = guild }), Substitute.For<IWorld>());
}
