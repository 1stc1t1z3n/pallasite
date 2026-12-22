using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The answer of the name window asks "why not now" again after the guild was reserved: the await took time</summary>
public class GuildFoundingRecheckTests
{
    private static async Task<(PlayerEntity Player, IGuildManager Guilds)> FoundWithAsync(Action<PlayerEntity> duringTheReservation)
    {
        var guilds = Substitute.For<IGuildManager>();
        using var world = new TickWorld(mobs: 0, players: 1, guilds: guilds);
        var p = world.Players[0];
        world.Tick(0);
        var options = new GuildOptions { CreateFee = 1000, CreateMinLevel = 1 };
        p.Player.Level = 10;
        p.SetPoint(EPoint.GOLD, 5000);
        p.GuildNameAskedUntil = p.UtcNow.AddMinutes(1);
        guilds.ReserveGuildAsync(Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<Pallasite.API.Language>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await Task.Yield();
            duringTheReservation(p);
            return new GuildData { Id = 77, Name = "Nome" };
        });

        await GuildFounding.FoundAsync(p, "Nome", options, NullLogger.Instance, TestContext.Current.CancellationToken);

        p.GetPoint(EPoint.GOLD).Should().Be(5000, "nothing was charged");
        p.Player.GuildId.Should().BeNull();
        await guilds.Received(1).AbandonGuildAsync(77, Arg.Any<CancellationToken>());
        return (p, guilds);
    }

    [Fact]
    public async Task ATradeThatBeginsWhileTheGuildIsReserved_StopsTheFounding_AndTheReservationGoesAsync() =>
        await FoundWithAsync(p => p.Trade = (Trade)RuntimeHelpers.GetUninitializedObject(typeof(Trade)));

    [Fact]
    public async Task AYangUnitThatBeginsWhileTheGuildIsReserved_StopsTheFounding_AndTheReservationGoesAsync()
    {
        var (p, _) = await FoundWithAsync(p => p.BeginYang());
        p.EndYang();
    }
}
