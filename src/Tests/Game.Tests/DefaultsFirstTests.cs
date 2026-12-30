using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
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

    [Theory]
    [InlineData("job:0:StartHp", "0")]
    [InlineData("job:1:StartSp", "-5")]
    [InlineData("job:2:HpPerHt", "4000000000")]
    [InlineData("job:3:SpPerLevelMin", "99")]
    [InlineData("job:4:AttackStatus", "luck")]
    [InlineData("job:7:St", "1")]
    [InlineData("game:drops:spiritstones:0", "stone")]
    public void AValueOutOfBoundsStopsTheStartWithItsKey(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        var start = () => Game(new() { [key] = value });

        start.Should().Throw<OptionsValidationException>().Which.Failures.Should().ContainSingle()
            .Which.Should().ContainEquivalentOf(key.Split(':')[0] == "job" ? key[..5] : "Game:Drops:SpiritStones:0");
    }

    private static Dictionary<string, string?> Stone(int at, string monster, params string[] chances)
    {
        var entry = new Dictionary<string, string?> { [$"Game:Drops:MetinStones:{at}:MonsterProtoId"] = monster, [$"Game:Drops:MetinStones:{at}:DropChance"] = "10" };
        for (var i = 0; i < chances.Length; i++) entry[$"Game:Drops:MetinStones:{at}:RankChance:{i}"] = chances[i];
        return entry;
    }

    [Fact]
    public void MetinStonesAreSortedOnceAtTheStart()
    {
        var drops = Game(Stone(0, "9002", "100").Concat(Stone(1, "9001", "60", "40")).ToDictionary()).Drops;

        drops.MetinStones.Select(m => m.MonsterProtoId).Should().Equal(9001, 9002);
    }

    [Fact]
    public void AMetinStoneTwiceOrShortOfChancesOrHalfWrittenStopsTheStart()
    {
        var twice = () => Game(Stone(0, "9001", "100").Concat(Stone(1, "9001", "100")).ToDictionary());
        var tooFew = () => Game(Stone(0, "9001", "60", "30"));
        var half = () => Game(new() { ["Game:Drops:MetinStones:0:DropChance"] = "10" });

        twice.Should().Throw<OptionsValidationException>().WithMessage("*monster 9001 twice*");
        tooFew.Should().Throw<OptionsValidationException>().WithMessage("*Game:Drops:MetinStones:0:RankChance*");
        half.Should().Throw<OptionsValidationException>().WithMessage("*Game:Drops:MetinStones:0:MonsterProtoId*");
    }

    private sealed class Said : ILogger<World>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Lines.Add(formatter(state, exception));
        }
    }

    private static async Task<List<string>> LoadWorldAsync(GameOptions options)
    {
        var map = Substitute.For<IMap>();
        map.Name.Returns("home");
        map.Width.Returns(1u);
        map.Height.Returns(1u);
        var atlas = Substitute.For<IAtlasProvider>();
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IAtlasProvider)).Returns(atlas);
        services.GetService(typeof(IOptions<GameOptions>)).Returns(Options.Create(options));
        var cache = Substitute.For<ICacheManager>();
        cache.KeysAsync(Arg.Any<string>()).Returns([]);
        var said = new Said();
        var shops = Substitute.For<INpcShopProvider>();
        shops.Shops.Returns([]);
        var world = new World(said, Substitute.For<IItemManager>(), cache, Substitute.For<ISpawnGroupProvider>(), services,
            shops, Substitute.For<IPartyManager>());
        atlas.GetAsync(world).Returns([map]);
        services.GetService(typeof(IServerBase)).Returns(Substitute.For<IServerBase>());
        await world.LoadAsync(TestContext.Current.CancellationToken);
        await world.InitAsync();
        return said.Lines;
    }

    [Fact]
    public async Task AKingdomThatStartsOnNoMapOrOnAClosedOneIsWarnedAboutAsync()
    {
        var options = new GameOptions { Empire = { [EEmpire.SHINSOO] = new Coordinates(5, 5), [EEmpire.CHUNJO] = new Coordinates(9_000_000, 5) }, Maps = { Closed = ["home"] } };

        var said = await LoadWorldAsync(options);

        said.Should().Contain(l => l.StartsWith("Game:Empire:1:", StringComparison.Ordinal) && l.Contains("Game:Maps:Closed"))
            .And.Contain(l => l.StartsWith("Game:Empire:2:", StringComparison.Ordinal) && l.Contains("no map"));
    }

    [Fact]
    public async Task ASpiritStoneOfTheOwnerThatIsNoItemStopsTheStart_AndTheBuiltInOnesAreNotAskedForAsync()
    {
        var owner = () => LoadWorldAsync(new GameOptions { Drops = { SpiritStones = [1234] } });
        var builtIn = () => LoadWorldAsync(new GameOptions { Drops = { SpiritStones = DropOptions.OriginalSpiritStones } });

        (await owner.Should().ThrowAsync<FatalLoadException>()).WithMessage("*Game:Drops:SpiritStones has 1234*");
        await builtIn.Should().NotThrowAsync();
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
