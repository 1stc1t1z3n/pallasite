using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>The built-in defaults lose to whatever an owner sets, and a list of an owner is the whole list.</summary>
public sealed class DefaultsFirstTests
{
    private static IConfiguration Server(Dictionary<string, string?> owner) =>
        new ConfigurationBuilder().AddInMemoryCollection(owner).AddPallasiteDefaults().Build(); // the order of the servers: settings, then defaults

    private static GameOptions Game(Dictionary<string, string?> owner)
    {
        using var services = new ServiceCollection().AddSingleton(Server(owner)).AddGameOptions().BuildServiceProvider();
        return services.GetRequiredService<IOptions<GameOptions>>().Value;
    }

    [Fact]
    public void WhatTheOwnerSetsWinsAndTheRestStays()
    {
        var owner = new Dictionary<string, string?> { ["game:empire:1:x"] = "1", ["job:0:St"] = "9" };

        using var read = new ConfigurationManager(); // what a server has: the defaults are added to settings already loaded
        read.AddInMemoryCollection(owner);
        read.AddPallasiteDefaults();
        var game = Game(owner);

        (read["job:0:St"], read["job:0:Ht"]).Should().Be(("9", "4"));
        (game.Empire[EEmpire.SHINSOO].X, game.Empire[EEmpire.SHINSOO].Y).Should().Be((1u, 966100u));
    }

    [Fact]
    public void AShorterListOfTheOwnerKeepsNothingOfTheDefaultOne()
    {
        var game = Game(new() { ["game:drops:spiritstones:0"] = "28430", ["game:drops:metinstones:0:monsterprotoid"] = "9001",
            ["game:drops:metinstones:0:dropchance"] = "10", ["game:drops:metinstones:0:rankchance:0"] = "100" });

        game.Drops.SpiritStones.Should().Equal(28430);
        game.Drops.MetinStones.Should().ContainSingle().Which.RankChance.Should().Equal(100);
    }

    [Fact]
    public void WithNothingSetTheStonesAreTheBuiltInOnes()
    {
        var drops = Game([]).Drops;

        drops.SpiritStones.Should().Equal(Enumerable.Range(28030, 14).Select(i => (uint)i));
        drops.MetinStones.Select(m => m.MonsterProtoId).Should().Equal(Enumerable.Range(8005, 10));
        drops.MetinStones[0].RankChance.Should().Equal(30, 30, 30, 9, 1);
    }
}
