using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Features;
using Pallasite.Game.Services;
using Pallasite.Game.World;

namespace Game.Tests;

/// <summary>The world tells the party when a player logs in or out, after spawning / saving, and never fails on it.</summary>
public class WorldPartyTests
{
    private readonly IMap _map = Substitute.For<IMap>();
    private readonly GameEvents _events = new();

    private async Task<World> WorldAsync(IPartyManager parties)
    {
        _map.Name.Returns("test_map");
        _map.Width.Returns(1u);
        _map.Height.Returns(1u);
        var atlas = Substitute.For<IAtlasProvider>();
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IAtlasProvider)).Returns(atlas);
        services.GetService(typeof(GameEvents)).Returns(_events);
        var cache = Substitute.For<ICacheManager>();
        cache.KeysAsync(Arg.Any<string>()).Returns([]);

        var world = new World(NullLogger<World>.Instance, Substitute.For<IItemManager>(), cache,
            Substitute.For<ISpawnGroupProvider>(), services, Substitute.For<INpcShopProvider>(), parties);
        atlas.GetAsync(world).Returns([_map]);
        await world.LoadAsync(TestContext.Current.CancellationToken);
        return world;
    }

    private IPlayerEntity Player(uint pid, string name = "hero")
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Name.Returns(name);
        player.Player.Returns(new PlayerData { Id = pid, Name = name });
        player.PositionX.Returns(1);
        player.PositionY.Returns(1);
        player.Map.Returns(_map);
        return player;
    }

    [Fact]
    public async Task Spawn_RelinksParty_AndDespawn_UnlinksAfterSavingAsync()
    {
        var parties = new PartyManager(new FakeTimeProvider());
        var world = await WorldAsync(parties);
        var player = Player(pid: 1);
        var party = parties.Join(1, "hero", 2, "friend", out _)!;
        parties.TryAddPendingInvite(1, 3, out _).Should().BeTrue();

        world.SpawnEntity(player);
        Received.InOrder(() =>
        {
            _map.SpawnEntity(player);
            player.SetParty(party);
        });

        await world.DespawnPlayerAsync(player);
        Received.InOrder(() =>
        {
            _ = player.OnDespawnAsync();
            _map.DespawnEntity(player);
            player.SetParty(null);
        });
        parties.TakePendingInvite(1, 3).Should().BeFalse();
        party.Members.Should().HaveCount(2, "a member who logs out stays in the party as offline");
    }

    [Fact]
    public async Task PartyFailure_DoesNotStopSpawnOrDespawnAsync()
    {
        var parties = Substitute.For<IPartyManager>();
        parties.GetPartyByMemberId(Arg.Any<uint>()).Throws(new InvalidOperationException("boom"));
        parties.When(p => p.ClearPendingInvites(Arg.Any<uint>())).Throw(new InvalidOperationException("boom"));
        var world = await WorldAsync(parties);
        var player = Player(pid: 1);

        world.SpawnEntity(player);
        _map.Received().SpawnEntity(player);
        world.GetPlayer("hero").Should().BeSameAs(player);

        await world.DespawnPlayerAsync(player);
        await player.Received().OnDespawnAsync();
        _map.Received().DespawnEntity(player);
        world.GetPlayer("hero").Should().BeNull();
    }

    [Fact]
    public async Task SaveFailsAtTheDespawn_ThePlayerStillLeavesTheMapAndTheSessionEndsAsync()
    {
        var world = await WorldAsync(new PartyManager(new FakeTimeProvider()));
        var player = Player(pid: 1);
        player.OnDespawnAsync().ThrowsAsync(new InvalidOperationException("boom"));
        world.SpawnEntity(player);

        await FluentActions.Awaiting(() => world.DespawnPlayerAsync(player)).Should()
            .ThrowAsync<InvalidOperationException>("the caller knows the save failed");

        _map.Received(1).DespawnEntity(player);
        player.Received(1).Disconnect();
    }

    private sealed class Left : IOn<PlayerLeft>
    {
        public List<PlayerLeft> Heard { get; } = [];
        public void On(in PlayerLeft e) => Heard.Add(e);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFeaturesHearThatThePlayerLeft_AfterTheSave_AndOnceAStayAsync(bool saveFails)
    {
        var world = await WorldAsync(new PartyManager(new FakeTimeProvider()));
        var left = new Left();
        _events.Add("test", left);
        var player = Player(pid: 1);
        var save = new TaskCompletionSource();
        player.OnDespawnAsync().Returns(save.Task);
        world.SpawnEntity(player);

        var leaving = world.DespawnPlayerAsync(player);
        await world.DespawnPlayerAsync(player); // the close of the connection, while the command saves
        world.DespawnEntity(player);
        left.Heard.Should().BeEmpty("the save has not ended");

        if (saveFails) save.SetException(new InvalidOperationException("boom"));
        else save.SetResult();
#pragma warning disable VSTHRD003 // started above
        await Task.WhenAny(leaving);
#pragma warning restore VSTHRD003
        leaving.IsFaulted.Should().Be(saveFails);
        await world.DespawnPlayerAsync(player);
        left.Heard.Should().Equal(new PlayerLeft(1, "hero"));

        player.OnDespawnAsync().Returns(Task.CompletedTask);
        world.SpawnEntity(player); // back again: another stay, another event
        await world.DespawnPlayerAsync(player);
        left.Heard.Should().Equal(new PlayerLeft(1, "hero"), new PlayerLeft(1, "hero"));
    }

    [Fact]
    public async Task APlayerTakenOutWithoutASave_IsNotToldToTheFeaturesAsync()
    {
        var world = await WorldAsync(new PartyManager(new FakeTimeProvider()));
        var left = new Left();
        _events.Add("test", left);
        var player = Player(pid: 1);
        world.SpawnEntity(player);

        world.DespawnEntity(player);

        world.GetPlayer("hero").Should().BeNull();
        await player.DidNotReceive().OnDespawnAsync();
        left.Heard.Should().BeEmpty("PlayerLeft says that the save has ended");
    }

    [Fact]
    public async Task DespawnBeforeTheMapTookTheSpawn_StillTakesThePlayerOutOfTheMapAsync()
    {
        var world = await WorldAsync(new PartyManager(new FakeTimeProvider()));
        var player = Player(pid: 1);
        player.Map.Returns((IMap?)null); // the map sets it in its next update
        world.SpawnEntity(player);

        await world.DespawnPlayerAsync(player);

        _map.Received(1).DespawnEntity(player);
    }

    [Fact]
    public async Task RefusedSession_DoesNotRemoveTheSessionInTheGameAsync()
    {
        var world = await WorldAsync(new PartyManager(new FakeTimeProvider()));
        var inTheGame = Player(pid: 1);
        var refused = Player(pid: 1);

        world.SpawnEntity(inTheGame);
        world.SpawnEntity(refused); // S1-64: one entity per character
        world.DespawnEntity(refused);

        world.GetPlayer("hero").Should().BeSameAs(inTheGame);
    }
}
