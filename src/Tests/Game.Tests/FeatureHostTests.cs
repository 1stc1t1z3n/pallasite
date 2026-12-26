using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Features;
using Pallasite.Game.PacketHandlers.Game;

namespace Game.Tests;

/// <summary>What the server does with the list of features (ADR-008): off by default, and a mistake stops the start with its name</summary>
public class FeatureHostTests
{
    private sealed class One : IFeature
    {
        public static string Id => "one";

        public static void Configure(IFeatureBuilder feature)
        {
            feature.Add<Part>();
            feature.AddCommand<OneCommand>();
            feature.AddPacketHandler<Fishing>();
        }
    }

    private sealed class SameId : IFeature
    {
        public static string Id => "one";
        public static void Configure(IFeatureBuilder feature) { }
    }

    private sealed class BadId : IFeature
    {
        public static string Id => "Not An Id";
        public static void Configure(IFeatureBuilder feature) { }
    }

    private sealed class Broken : IFeature
    {
        public static string Id => "broken";
        public static void Configure(IFeatureBuilder feature) => feature.Add<BrokenPart>();
    }

    private sealed class Part : IOn<PlayerLeft>
    {
        public int Heard { get; private set; }
        public void On(in PlayerLeft e) => Heard++;
    }

    private sealed class BrokenPart
    {
        public BrokenPart() => throw new InvalidOperationException("no table");
    }

    [Command("one", "")]
    private sealed class OneCommand : ICommandHandler
    {
        public Task ExecuteAsync(CommandContext context) => Task.CompletedTask;
    }

    /// <summary>A packet with a placeholder: a feature may take it</summary>
    private sealed class Fishing : IGamePacketHandler<ChangeNameRequest>
    {
        public Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default) => Task.CompletedTask;
    }

    /// <summary>A packet of the core</summary>
    private sealed class Moves : IGamePacketHandler<CharacterMove>
    {
        public Task ExecuteAsync(GamePacketContext<CharacterMove> ctx, CancellationToken token = default) => Task.CompletedTask;
    }

    private static ServiceProvider Server(Action<IServiceCollection> features, params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(x => x.Key, x => (string?)x.Value)).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration)
            .AddSingleton<GameEvents>().AddSingleton<FeatureHost>();
        features(services);
        return services.BuildServiceProvider();
    }

    private static (ICommandManager Commands, GameEvents Events) Start(ServiceProvider server)
    {
        var commands = Substitute.For<ICommandManager>();
        server.GetRequiredService<FeatureHost>().Start(commands, Substitute.For<IQuestManager>());
        return (commands, server.GetRequiredService<GameEvents>());
    }

    [Fact]
    public void AFeatureOfTheList_DoesNothing_UntilItIsEnabled()
    {
        using var off = Server(x => x.AddFeature<One>());
        var (commands, events) = Start(off);

        events.PlayerLeft.Raise(new(1, "x"));

        commands.ReceivedCalls().Should().BeEmpty();
        off.GetRequiredService<FeatureHost>().PacketHandlers.Should().BeEmpty();
        off.GetRequiredService<Part>().Heard.Should().Be(0);
    }

    [Fact]
    public void AnEnabledFeature_GetsItsCommands_ItsEvents_AndItsPackets()
    {
        using var on = Server(x => x.AddFeature<One>(), ("Features:one:Enabled", "true"));
        var (commands, events) = Start(on);

        events.PlayerLeft.Raise(new(1, "x"));

        commands.Received(1).Register(typeof(OneCommand));
        on.GetRequiredService<FeatureHost>().PacketHandlers.Should().Equal(typeof(Fishing));
        on.GetRequiredService<Part>().Heard.Should().Be(1);
    }

    private sealed class WithList : IFeature
    {
        public static string Id => "list";
        public static void Configure(IFeatureBuilder feature) => feature.AddOptions<ListOptions>();
    }

    private sealed class ListOptions
    {
        public IList<int> Numbers { get; } = [1, 2, 3];
    }

    [Fact]
    public void AListInTheSettings_ReplacesItsDefault()
    {
        using var server = Server(x => x.AddFeature<WithList>(), ("Features:list:Numbers:0", "9"));

        server.GetRequiredService<IOptions<ListOptions>>().Value.Numbers.Should().Equal(9);
    }

    [Fact]
    public void AMistakeInTheList_StopsTheStart()
    {
        var twice = () => Server(x => x.AddFeature<One>().AddFeature<SameId>());
        twice.Should().Throw<InvalidOperationException>().WithMessage("*'one' already*");

        var badId = () => Server(x => x.AddFeature<BadId>());
        badId.Should().Throw<InvalidOperationException>().WithMessage("*not a feature id*");

        using var typo = Server(x => x.AddFeature<One>(), ("Features:onne:Enabled", "true"));
        var start = () => Start(typo);
        start.Should().Throw<FatalLoadException>().WithMessage("Features:onne*it has: one*");

        using var notABool = Server(x => x.AddFeature<One>(), ("Features:one:Enabled", "yes"));
        var startIt = () => Start(notABool);
        startIt.Should().Throw<FatalLoadException>().WithMessage("Features:*'yes'*Features:one:Enabled*");
    }

    [Fact]
    public void AFeatureThatCannotStart_StopsTheStart_WithItsName_OnlyWhenItIsOn()
    {
        using var off = Server(x => x.AddFeature<Broken>());
        var startOff = () => Start(off);
        startOff.Should().NotThrow();

        using var on = Server(x => x.AddFeature<Broken>(), ("Features:broken:Enabled", "true"));
        var startOn = () => Start(on);
        startOn.Should().Throw<FatalLoadException>().WithMessage("Feature 'broken' could not start: no table");
    }

    [Fact]
    public void APacketOfTheCore_IsNotForAFeature_ButOneWithAPlaceholderIs()
    {
        Type[] core = [typeof(CharacterMoveHandler), typeof(IgnoredClientPacketsHandler)];

        FeatureHost.CheckedPacketHandlers(core, [("one", typeof(Fishing))]).Should().Equal(typeof(Fishing));
        var move = () => FeatureHost.CheckedPacketHandlers(core, [("one", typeof(Moves))]);
        move.Should().Throw<FatalLoadException>().WithMessage("Feature 'one':*CharacterMove*CharacterMoveHandler*");
        var both = () => FeatureHost.CheckedPacketHandlers(core, [("one", typeof(Fishing)), ("two", typeof(Fishing))]);
        both.Should().Throw<FatalLoadException>().WithMessage("Feature 'two':*");
    }
}
