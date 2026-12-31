using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>CT-09: what a portal reads, when it takes a player and when it does not (docs/design/world/portals.md)</summary>
public sealed class PortalTests : IDisposable
{
    private const int X = 50_000, Y = 50_000; // where the portal stands
    private const int THERE = 70_000;
    private const int RADIUS = 300;

    private sealed class Lines(List<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => lines.Add(formatter(state, exception));
    }

    private readonly TickWorld _tick = new(0, 0, ground: at => at.X >= 90_000 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
    private uint _nextId = 100;

    public PortalTests()
    {
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1; // somebody serves the destination of a warp
        Options.WarpSeconds = 0; // the waits have their own tests
    }

    public void Dispose() => _tick.Dispose();

    private PortalOptions Options => _tick.Get<IOptions<GameOptions>>().Value.Portals;
    private Map Real => (Map)_tick.World.GetMapAt(0, 0)!;

    private MonsterEntity Stands(EEntityType type = EEntityType.GOTO, string name = "gate 700 700", Map? on = null,
        EEmpire empire = EEmpire.NEUTRAL, int x = X, int y = Y)
    {
        var id = _nextId++;
        _tick.Get<IMonsterManager>().GetMonster(id).Returns(new MonsterData
        {
            Id = id, Name = name, TranslatedName = "Gate 1 1", Type = type, Empire = empire, Level = 70, Hp = 1, DamageRange = [1, 1],
            Enchantments = new byte[6], Resists = new byte[11]
        });
        var portal = new MonsterEntity(_tick.Get<IMonsterManager>(), _tick.Get<IDropProvider>(), _tick.Get<IAnimationManager>(),
            _tick.Get<IServiceProvider>(), on ?? Real, Substitute.For<ILogger>(), id, x, y);
        _tick.World.SpawnEntity(portal);
        _tick.Tick();
        return portal;
    }

    private PlayerEntity Player(int x = X + 1_000, int y = Y, byte level = 1, EEmpire empire = EEmpire.SHINSOO, bool spawn = true)
    {
        var connection = new FakeConnection(_tick.Get<IServerBase>()) { Packets = [] };
        var data = new PlayerData
        {
            Id = _nextId++, Name = $"P{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = x, PositionY = y, Level = level,
            Empire = empire
        };
#pragma warning disable CA2000 // the world owns it from here
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        player.Health = 1_000_000;
        if (spawn)
        {
            _tick.World.SpawnEntity(player);
            _tick.Tick();
        }

        return player;
    }

    /// <summary>He walks: the position changes by the tick, not by being put there</summary>
    private void WalkTo(PlayerEntity player, int x, int y = Y)
    {
        player.Goto(x, y, _tick.Now);
        for (var i = 0; i < 2_000 && player.State == EEntityState.MOVING; i++) _tick.Tick(50);
        _tick.Tick();
    }

    private static List<object> Packets(PlayerEntity player) => ((FakeConnection)player.Connection).Packets!;
    private static List<string> Texts(PlayerEntity player) => [.. Packets(player).OfType<ChatOutcoming>().Select(x => x.Message)];
    private static bool Travelled(PlayerEntity player) => (player.PositionX, player.PositionY) == (THERE, THERE);

    [Theory]
    [InlineData("gate 700 25", 70_000, 2_500)]
    [InlineData("gate  700  25 ", 70_000, 2_500)]
    [InlineData("old gate.700 25", 70_000, 2_500)] // no space after the dot
    [InlineData("gate 3 700 25", 70_000, 2_500)]
    [InlineData("\u00c7\u00d1?? 0 0", 0, 0)] // a label in another encoding
    [InlineData("gate 21474836 1", 2_147_483_600, 100)]
    [InlineData("700 25", 70_000, 2_500)]
    public void TheDestination_IsTheLastTwoNumbersOfTheName(string name, int x, int y)
    {
        Portal.TryParse(name, out var px, out var py).Should().BeTrue();
        (px, py).Should().Be((x, y));
    }

    [Theory]
    [InlineData("gate 21474837 1")]
    [InlineData("gate 99999999999 1")]
    [InlineData("gate -700 25")]
    [InlineData("gate 700 -25")]
    [InlineData("gate 700")]
    [InlineData("gate 700 25 a")]
    [InlineData("gate")]
    [InlineData("")]
    [InlineData(null)]
    public void AnythingElse_IsNoDestination(string? name) => Portal.TryParse(name, out _, out _).Should().BeFalse();

    [Theory]
    [InlineData(EEntityType.GOTO, "gate 700 700", true)]
    [InlineData(EEntityType.WARP, "gate 700 700", true)]
    [InlineData(EEntityType.NPC, "gate 700 700", false)]
    [InlineData(EEntityType.GOTO, "gate", false)]
    [InlineData(EEntityType.GOTO, "gate 900 700", false)] // blocked
    [InlineData(EEntityType.WARP, "gate 900 700", false)]
    [InlineData(EEntityType.GOTO, "gate 9000000 700", false)] // outside the map
    [InlineData(EEntityType.WARP, "gate 9000000 700", false)] // no map
    public void AnOpenPortal_HasADestinationWhereOneCanStand(EEntityType type, string name, bool open)
    {
        (Portal.Open(Stands(type, name), Real, _tick.Get<IServiceProvider>(), new Lines([])) is not null).Should().Be(open);
        _tick.LoggedErrors.Should().Be(0);
    }

    [Theory]
    [InlineData("gate 900 700", "blocked ground")]
    [InlineData("gate 9000000 700", "no map is at its destination")]
    [InlineData("gate", "does not end in two whole numbers")]
    public void AClosedPortal_IsNamedWithItsMapAndPoint(string name, string why)
    {
        var closed = Stands(name: name);
        var lines = new List<string>();

        Portal.Open(closed, Real, _tick.Get<IServiceProvider>(), new Lines(lines)).Should().BeNull();

        lines.Should().ContainSingle().Which.Should().Contain($"({name}) on test_map at 50000|50000 is closed").And.Contain(why);
        var player = Player();
        WalkTo(player, X);
        player.PositionX.Should().Be(X, "it does nothing");
        Texts(player).Should().BeEmpty();
    }

    /// <summary>
    /// At full speed (10 ms ticks) across the edge of the portal, 69 units of it on the way: the view is worked out only
    /// every 100 units of a walk, but the portal under him is looked at on every tick
    /// </summary>
    [Fact]
    public void WhoCrossesItsEdgeAtFullSpeed_IsMoved()
    {
        Stands();
        var player = Player(y: Y + RADIUS - 2);

        player.Goto(X - 1_000, Y + RADIUS - 2, _tick.Now);
        for (var i = 0; i < 1_000 && player.State == EEntityState.MOVING; i++) _tick.Tick(10);

        Travelled(player).Should().BeTrue();
    }

    [Fact]
    public void WhoWalksIn_IsMoved_AndWhoStaysOutsideIsNot()
    {
        Stands();
        var (walks, near) = (Player(), Player());

        WalkTo(near, X + RADIUS + 1);
        near.PositionX.Should().Be(X + RADIUS + 1);
        WalkTo(walks, X);

        Travelled(walks).Should().BeTrue();
        Travelled(near).Should().BeFalse();
        Packets(walks).Should().NotContain(x => x is Warp, "a GOTO needs no reconnection");
        Packets(walks).OfType<RemoveCharacter>().Should().Contain(x => x.Vid == walks.Vid, "the client is shown the new place");
        Packets(walks).OfType<SpawnCharacter>().Should().Contain(x => x.Vid == walks.Vid && x.PositionX == THERE);
        near.NearbyEntities.Contains(walks).Should().BeFalse("he is out of view");
    }

    [Fact]
    public void TwoPortalsThatPointToEachOther_DoNotSendAnyoneBack()
    {
        Stands();
        Stands(name: "back 500 500", x: THERE, y: THERE);
        var player = Player();

        WalkTo(player, X);
        Travelled(player).Should().BeTrue();
        for (var i = 0; i < 100; i++) _tick.Tick(50);
        WalkTo(player, THERE + 100, THERE);
        player.PositionX.Should().Be(THERE + 100, "he moves inside the radius and stays");

        WalkTo(player, THERE + 1_000, THERE);
        WalkTo(player, THERE, THERE);
        (player.PositionX, player.PositionY).Should().Be((X, Y), "he left the radius and came back");
    }

    [Fact]
    public void WhoComesIntoTheWorldOnAPortal_OrIsPutOrPushedOnOne_Stays()
    {
        Stands();
        var (enters, put, pushed) = (Player(X), Player(), Player());
        put.Move(X, Y);
        pushed.Sync(X + 100, Y);

        for (var i = 0; i < 20; i++) _tick.Tick(50);
        WalkTo(enters, X + 100);
        WalkTo(put, X + 200);
        WalkTo(pushed, X);

        new[] { enters, put, pushed }.Should().NotContain(x => Travelled(x));
        WalkTo(pushed, X + 1_000);
        WalkTo(pushed, X);
        Travelled(pushed).Should().BeTrue("he walked out and in");
    }

    [Fact]
    public void AWarp_SendsThePlayerToThePointOfTheWorld()
    {
        Stands(EEntityType.WARP);
        var player = Player();

        WalkTo(player, X);

        player.WarpTo.Should().Be((THERE, THERE));
    }

    [Fact]
    public void InACopy_AGotoStaysInTheCopy_AndAWarpIsAWayOut()
    {
        var copy = _tick.World.MakeCopy("test_map")!;
        Stands(on: copy);
        Stands(EEntityType.WARP, "out 600 600", copy, x: THERE, y: THERE + 2_000);
        var player = Player(spawn: false);
        _tick.World.Enter(player.Player.Id, copy, (X + 1_000, Y), (60_000, 60_000)).Should().NotBeNull();
        _tick.World.SpawnEntity(player);
        _tick.Tick();

        WalkTo(player, X);
        Travelled(player).Should().BeTrue();
        player.Map.Should().BeSameAs(copy);

        WalkTo(player, THERE, THERE + 2_000);
        player.WarpTo.Should().Be((60_000, 60_000));
    }

    private void Refused(PlayerEntity player, Text text, int argument = 0)
    {
        WalkTo(player, X);
        Travelled(player).Should().BeFalse();
        player.WarpTo.Should().BeNull();
        WalkTo(player, X + 100);
        Texts(player).Should().Equal([text.Format(player.Language, argument)], "told once, not at every step");
    }

    [Fact]
    public void OfAnotherKingdom_Refused()
    {
        Stands(empire: EEmpire.JINNO);
        Refused(Player(), Pallasite.Game.Texts.Travel.OtherKingdom);
        var own = Player(empire: EEmpire.JINNO);
        WalkTo(own, X);
        Travelled(own).Should().BeTrue();
    }

    [Fact]
    public void BelowTheLevelOfTheMap_Refused_AndTheLevelOfThePortalItselfIsNoLimit()
    {
        Stands(EEntityType.WARP); // of level 70
        var free = Player(level: 1);
        WalkTo(free, X);
        free.WarpTo.Should().NotBeNull();

        Options.MinLevel["TEST_MAP"] = 30;
        Refused(Player(level: 29), Pallasite.Game.Texts.Travel.Level, 30);
        var high = Player(level: 30);
        WalkTo(high, X);
        high.WarpTo.Should().NotBeNull();
        var npc = Player(X + 5_000, level: 40);
        npc.TryTravel(THERE, THERE, minLevel: 41).Should().BeFalse("the higher of the two");
        npc.TryTravel(THERE, THERE, minLevel: 20).Should().BeTrue();
        npc.TryTravel(THERE, THERE).Should().BeFalse("one warp at a time");
    }

    [Fact]
    public void Dead_Refused_WithNoText()
    {
        Stands();
        var player = Player();
        player.Die();

        player.WhyNotTravel().Should().Be(((Text?)null, 0));
        player.TryTravel(THERE, THERE).Should().BeFalse();
        player.WarpTo.Should().BeNull();
        Texts(player).Should().BeEmpty();
    }

    [Theory]
    [InlineData("shop", false)]
    [InlineData("dialog", false)]
    [InlineData("trade written", true)]
    [InlineData("market", true)]
    [InlineData("reward", true)]
    [InlineData("price of a journey", true)]
    public void WithSomethingOpen_OrBeingWritten_Refused(string what, bool busy)
    {
        Stands();
        var player = Player();
        switch (what)
        {
            case "shop": player.Shop = Substitute.For<IShop>(); break;
            case "trade written": player.PendingTrades = 1; break;
            case "market": player.MarketBusy = true; break;
            case "reward": player.RewardPending = true; break;
            case "price of a journey": player.BeginPaying(); break;
            default: player.CurrentQuest = Substitute.For<IQuest>(); break;
        }

        Refused(player, busy ? Pallasite.Game.Texts.Travel.Busy : Pallasite.Game.Texts.Travel.CloseWindow);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterAHit_APortalTakesHim_AndAnNpcMakesHimWait(bool ofAPlayer)
    {
        Stands();
        var (hurt, striker) = (Player(), Player(empire: EEmpire.JINNO));
        IEntity monster = Stands(EEntityType.MONSTER, "dog", x: X + 9_000);
        hurt.Damage(ofAPlayer ? striker : monster, EDamageType.NORMAL, 1);
        (ofAPlayer ? hurt : (Entity)monster).Damage(striker, EDamageType.NORMAL, 1);

        foreach (var player in new[] { hurt, striker })
        {
            player.WhyNotTravel(afterFight: true)!.Value.Should().Be((Pallasite.Game.Texts.Travel.InAFight, 10));
            player.TryTravel(THERE, THERE, afterFight: true).Should().BeFalse();
            player.WarpTo.Should().BeNull();
        }

        foreach (var player in new[] { hurt, striker })
        {
            WalkTo(player, X);
            Travelled(player).Should().BeTrue();
        }

        for (var i = 0; i < 10; i++) _tick.Tick(1_000);
        striker.WhyNotTravel(afterFight: true).Should().BeNull();
    }

    [Fact]
    public void WithAnEnemyOfAGuildWarInSight_Refused()
    {
        var wars = Substitute.For<Pallasite.Game.GuildWars.IGuildWarRules>();
        var pvp = _tick.Get<PvpManager>();
        typeof(PvpManager).GetField("_wars", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(pvp, wars);
        Stands();
        var (one, enemy) = (Player(), Player(X + 9_000));
        one.Player.GuildId = 1;
        enemy.Player.GuildId = 2;
        wars.AreEnemies(one, enemy).Returns(true);

        Refused(one, Pallasite.Game.Texts.Travel.InAWar);
        WalkTo(enemy, X + 30_000);
        WalkTo(one, X + 1_000);
        WalkTo(one, X);
        Travelled(one).Should().BeTrue("nobody of the other guild is there");
    }

    [Fact]
    public void WhoJustArrived_WaitsForTheNextWarp_ByAPortalOrAnNpc()
    {
        Options.WarpSeconds = 5;
        Stands(EEntityType.WARP);
        var player = Player(X + 400); // as an arrival beside the way back

        WalkTo(player, X + 200);
        player.WarpTo.Should().BeNull();
        Texts(player).Should().ContainSingle().Which.Should().Be(Pallasite.Game.Texts.Travel.TooSoon.Format(player.Language, 5));
        player.TryTravel(THERE, THERE).Should().BeFalse();
        for (var i = 0; i < 5; i++) _tick.Tick(1_000);
        player.WarpTo.Should().BeNull("he has to walk out first");

        WalkTo(player, X + 400);
        WalkTo(player, X + 200);
        player.WarpTo.Should().NotBeNull();
    }

    [Fact]
    public void InsideAMap_TheWaitIsShort()
    {
        Options.WarpSeconds = 5;
        Stands();
        Stands(name: "back 500 500", x: THERE + 310, y: THERE);
        var player = Player(X + 310);

        WalkTo(player, X + 290);
        Travelled(player).Should().BeTrue("the wait of a warp is not for it");
        player.WhyNotTravel(inside: true)!.Value.Should().Be((Pallasite.Game.Texts.Travel.TooSoon, 1));
        _tick.Tick(1_000);
        player.WhyNotTravel(inside: true).Should().BeNull();
    }

    [Fact]
    public void AMapThatNobodyServes_IsSaidOnceAMinute()
    {
        var world = _tick.World;
        var remote = new RemoteMap(world, "far_map", new Coordinates(), 1, 1);
        var maps = (Pallasite.Core.Utils.Grid<IMap>)typeof(World).GetField("_world", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(world)!;
        maps.Set(0, 0, remote);
        var (one, other) = (Player(), Player());

        one.TryTravel(100, 100).Should().BeFalse();
        var said = remote.NextDownLog;
        said.Should().BeGreaterThan(TimeSpan.Zero);
        _tick.Tick(1_000);
        other.TryTravel(100, 100).Should().BeFalse();
        remote.NextDownLog.Should().Be(said, "no second line");
        Texts(other).Should().Equal(Pallasite.Game.Texts.Travel.CannotTravel.Format(other.Language));
        for (var i = 0; i < 60; i++) _tick.Tick(1_000);
        other.TryTravel(100, 100).Should().BeFalse();
        remote.NextDownLog.Should().BeGreaterThan(said);
        (one.WarpTo ?? other.WarpTo).Should().BeNull();
    }

    [Fact]
    public void WhoIsPushedOnAPortal_IsNotTaken_NorByHisNextStep()
    {
        Stands();
        var player = Player(X + 500);

        player.Push(X + 1_500, Y, 300).Should().BeTrue();
        player.PositionX.Should().BeLessThanOrEqualTo(X + RADIUS, "the push ends inside the radius");
        _tick.Tick(50);
        WalkTo(player, X);
        Travelled(player).Should().BeFalse();

        WalkTo(player, X + 1_000);
        WalkTo(player, X);
        Travelled(player).Should().BeTrue();
    }

    [Fact]
    public async Task ThePriceOfAJourney_IsAScope_ThatEndsAlsoWithAnErrorAsync()
    {
        var player = Player();
        async Task PayAsync(bool fails)
        {
            using (player.BeginPaying())
            {
                await Task.Yield();
                player.TravelPaying.Should().BeTrue();
                FluentActions.Invoking(player.BeginPaying).Should().Throw<InvalidOperationException>();
                player.TryTravel(THERE, THERE).Should().BeFalse("it closes before the travel");
                if (fails) throw new IOException("the database is down");
            }
        }

        await FluentActions.Awaiting(() => PayAsync(true)).Should().ThrowAsync<IOException>();
        player.TravelPaying.Should().BeFalse();
        await PayAsync(false);
        player.TryTravel(THERE, THERE).Should().BeTrue();
    }

    [Fact]
    public void WithAYangUnitOfUnknownOutcome_Refused()
    {
        var player = Player();
        player.BeginYang();
        player.WhyNotTravel()!.Value.Text.Should().BeSameAs(Pallasite.Game.Texts.Travel.Busy);
        player.EndYang();
        player.WhyNotTravel().Should().BeNull();
    }

    [Fact]
    public void AnNpc_TakesNobodyToAMapThatIsOnlyCopied()
    {
        var player = Player();
        typeof(PlayerEntity).GetField("_onlyCopied", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(player, new Copied());

        player.TryTravel(THERE, THERE).Should().BeFalse();

        player.WarpTo.Should().BeNull();
        Texts(player).Should().Equal(Pallasite.Game.Texts.Travel.CannotTravel.Format(player.Language));
    }

    [Fact]
    public void APortalThatLeavesTheMap_TakesNobody()
    {
        var portal = Stands();
        _tick.World.SpawnEntity(portal); // placed twice: it is in the list once
        _tick.Tick();
        _tick.World.DespawnEntity(portal);
        _tick.Tick();
        var player = Player();

        WalkTo(player, X);

        Travelled(player).Should().BeFalse();
    }

    private sealed class Copied : IOnlyCopied
    {
        public bool IsOnlyCopied(string mapName) => mapName == "test_map";
    }

    [Fact]
    public void APortalToAMapThatIsOnlyCopied_IsLoggedAsClosed_AndIsOnlyADoorThatSaysWhereTheGuardIs()
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IOnlyCopied)).Returns(new Copied());
        var lines = new List<string>();

        var door = Portal.Open(Stands(EEntityType.WARP), Real, services, new Lines(lines));
        door.Should().NotBeNull("the door is kept: who walks in is told where the guard is");
        door!.Door.Should().Be("test_map");
        lines.Should().ContainSingle().Which.Should().Contain("test_map only exists to be copied");
        Portal.Open(Stands(), Real, services, new Lines(lines)).Should().NotBeNull("a GOTO is of who is inside");
    }

    [Fact]
    public void InADuel_Refused()
    {
        Stands();
        var (one, other) = (Player(), Player());
        var pvp = _tick.Get<PvpManager>();
        pvp.Request(one, other);
        pvp.Request(other, one);
        pvp.IsDueling(one).Should().BeTrue();

        one.WhyNotTravel()!.Value.Text.Should().BeSameAs(Pallasite.Game.Texts.Travel.InADuel);
        WalkTo(one, X);
        Travelled(one).Should().BeFalse();
    }

    [Fact]
    public void WalkingBesideAPortal_AllocatesNothing()
    {
        Stands();
        var player = Player(X + 2_000);
        ((FakeConnection)player.Connection).Packets = null;
        var best = long.MaxValue;
        for (var round = 0; round < 20 && best > 0; round++)
        {
            player.Goto(X + 2_000 + (round % 2 == 0 ? 1_000 : 0), Y, _tick.Now);
            _tick.Tick(50);
            best = Math.Min(best, AllocationProbe.Bytes(() =>
            {
                for (var i = 0; i < 10; i++) _tick.Tick(10);
            }));
        }

        best.Should().Be(0);
    }
}
