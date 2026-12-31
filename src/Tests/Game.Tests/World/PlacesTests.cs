using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Features;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>DG-03, the part that needs no packet: the place of a character on a copy, its saves, its lookup and its end (docs/design/dungeons/instances.md)</summary>
public sealed class PlacesTests : IDisposable
{
    private const int EXIT_X = 60_000, EXIT_Y = 60_000;
    private const int ENTRY_X = 50_000, ENTRY_Y = 50_000;

    private readonly TickWorld _tick = new(0, 0);
    private readonly DungeonOptions _options;
    private uint _nextId = 100;

    public PlacesTests()
    {
        _options = _tick.Get<IOptions<GameOptions>>().Value.Dungeons;
        (_options.MaxCopies, _options.IdleSeconds, _options.AbsentSeconds, _options.MaxWaitingPerOwner) = (30, 60, 20, 1);
    }

    public void Dispose() => _tick.Dispose();

    private World World => _tick.World;

    private Map Copy(long owner = 0) => World.MakeCopy("test_map", owner)!;

    private (PlayerEntity Player, FakeConnection Connection) NewPlayer(PlayerData? saved = null, TickWorld? on = null)
    {
        on ??= _tick;
        var data = saved ?? new PlayerData
        {
            Id = _nextId++, Name = $"P{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000
        };
        if (saved is null) AddRow(on, data);
        var connection = new FakeConnection(on.Get<IServerBase>());
#pragma warning disable CA2000 // the world owns it from here
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(on.Get<IServiceProvider>(), on.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        return (player, connection);
    }

    // without its row the write-behind refuses the first save ("selected again") and the player writes nothing more: a race with the test
    private static void AddRow(TickWorld on, PlayerData data)
    {
        using var scope = on.Get<IServiceProvider>().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Players.Add(new Player
        {
            Id = data.Id, AccountId = Guid.NewGuid(), Name = data.Name, Empire = EEmpire.CHUNJO, CreatedAt = default,
            UpdatedAt = default, PlayerClass = (byte)data.PlayerClass, SkillGroup = 0, PlayTime = 0, Level = 1, Experience = 0,
            Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = data.PositionX, PositionY = data.PositionY, Health = 1, Mana = 1,
            Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
        });
        db.SaveChanges();
    }

    /// <summary>The connection ended and the logout ran: the world has no entity of the character</summary>
    private void Lose(PlayerEntity player)
    {
        player.LeftTheGame = true;
        World.DespawnEntity(player);
        _tick.Tick(0.2);
    }

    private void Seconds(int seconds)
    {
        for (var i = 0; i < seconds; i++) _tick.Tick(1_000);
    }

    [Fact]
    public void Enter_GivesThePlace_FindableByCharacter_AndTheSavesWriteTheExit()
    {
        var copy = Copy();
        var (player, _) = NewPlayer();
        World.SpawnEntity(player);
        _tick.Tick();
        player.SavePlayerSnapshot();
        player.Player.PositionX.Should().Be(player.PositionX, "no place yet");

        var place = World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));

        place.Should().NotBeNull();
        World.PlaceOf(player.Player.Id).Should().BeSameAs(place);
        World.PlaceOf(player.Player.Id + 1).Should().BeNull();
        copy.PlaceCount.Should().Be(1);
        (player.Player.PositionX, player.Player.PositionY).Should().Be((EXIT_X, EXIT_Y), "the database has the exit from the moment of the entry");
        player.SavePlayerSnapshot();
        (player.Player.PositionX, player.Player.PositionY).Should().Be((EXIT_X, EXIT_Y));
    }

    [Fact]
    public async Task APlaceThatEndsBetweenTheEntryAndTheSpawn_SendsTheCharacterToTheExit_NotToTheSharedMapAtTheEntry()
    {
        var copy = Copy();
        var (player, _) = NewPlayer();
        World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y)).Should().NotBeNull();
        await World.PutAtTheEntryAsync(player);
        (player.PositionX, player.PositionY).Should().Be((ENTRY_X, ENTRY_Y), "the selection put it at the entry");

        World.RemovePlace(player.Player.Id); // the absence, or the end of the copy, in the moment between
        World.SpawnEntity(player);

        (player.PositionX, player.PositionY).Should().Be((EXIT_X, EXIT_Y));
        player.SpawnedOn.Should().BeSameAs(World.GetMapByName("test_map"), "the shared map, at the exit");
        player.CopyPlace.Should().BeNull();
        copy.PlayerCount.Should().Be(0);
    }

    [Fact]
    public void Enter_IsRefused_ForWhatIsNotACopyThatTakesPlayers()
    {
        var copy = Copy();
        var original = (Map)World.GetMapByName("test_map")!;
        var (a, _) = NewPlayer();

        World.Enter(a.Player.Id, original, (1, 1), (2, 2)).Should().BeNull("not a copy");
        World.Enter(a.Player.Id, copy, (-5, -5), (2, 2)).Should().BeNull("the entry is outside the copy");
        World.Enter(a.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y)).Should().NotBeNull();
        World.Enter(a.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y)).Should().BeNull("one place per character");
        var closing = Copy();
        closing.Closing = true;
        World.Enter(a.Player.Id + 1, closing, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y)).Should().BeNull("it closes");
        World.PlaceCount.Should().Be(1, "what was refused changed nothing");
    }

    private sealed class Heard : IOn<PlayerEntered>
    {
        public int Count;
        public void On(in PlayerEntered e) => Count++;
    }

    [Fact]
    public void ACharacterWithAPlace_ComesInOnTheCopy_ThroughTheWorld_AndTheFeaturesHearIt()
    {
        var heard = new Heard();
        _tick.Get<GameEvents>().Add("test", heard);
        var copy = Copy();
        var (player, _) = NewPlayer();
        World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));

        World.SpawnEntity(player); // its position says the original map
        _tick.Tick();

        player.SpawnedOn.Should().BeSameAs(copy);
        player.CopyPlace.Should().BeSameAs(World.PlaceOf(player.Player.Id));
        copy.PlayerCount.Should().Be(1);
        ((Map)World.GetMapByName("test_map")!).Entities.Should().NotContain(player);
        heard.Count.Should().Be(1, "it came in through the world: the contract of the features");
    }

    [Fact]
    public void ACopyWaitingForItsPlayer_DoesNotCloseForWantOfPlayers_ButTheAbsentPlaceEnds()
    {
        var copy = Copy();
        World.Enter(500, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));

        Seconds(15);
        World.Copies.Should().Contain(copy);
        World.PlaceOf(500).Should().NotBeNull();

        Seconds(10);
        World.PlaceOf(500).Should().BeNull("absent for 20 s");
        copy.PlaceCount.Should().Be(0);
        World.Copies.Should().Contain(copy, "the idle time starts when the place ends");

        Seconds(70);
        World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void LosingTheConnection_KeepsThePlace_ForTheAbsentTime_AndALoginComesBackToTheCopy()
    {
        var copy = Copy();
        var (first, _) = NewPlayer();
        World.Enter(first.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        World.SpawnEntity(first);
        Seconds(3);
        World.PlaceOf(first.Player.Id).Should().NotBeNull();

        Lose(first);
        Seconds(10);
        World.PlaceOf(first.Player.Id).Should().NotBeNull("it is kept");

        var (again, _) = NewPlayer(first.Player);
        World.SpawnEntity(again);
        _tick.Tick();
        again.SpawnedOn.Should().BeSameAs(copy);
        Seconds(30);
        World.PlaceOf(first.Player.Id).Should().NotBeNull("it is in the world on its copy: it is not absent");
    }

    [Fact]
    public void ALoginAfterTheAbsentTime_IsAtTheExit_OnTheOriginalMap()
    {
        var copy = Copy();
        var (first, _) = NewPlayer();
        World.Enter(first.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        World.SpawnEntity(first);
        _tick.Tick();
        first.SavePlayerSnapshot();
        Lose(first);
        Seconds(25);
        World.PlaceOf(first.Player.Id).Should().BeNull();

        var (again, _) = NewPlayer(first.Player);
        again.PositionX = first.Player.PositionX; // what the login does with the row
        again.PositionY = first.Player.PositionY;
        World.SpawnEntity(again);
        _tick.Tick();

        (again.PositionX, again.PositionY).Should().Be((EXIT_X, EXIT_Y));
        again.SpawnedOn.Should().BeSameAs(World.GetMapByName("test_map"));
        again.CopyPlace.Should().BeNull();
    }

    [Fact]
    public void AfterACrash_NothingIsInMemory_AndTheRowHasTheExit()
    {
        var copy = Copy();
        var (player, _) = NewPlayer();
        World.SpawnEntity(player);
        World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        _tick.Tick();
        var row = new PlayerData
        {
            Id = player.Player.Id, Name = player.Player.Name, PlayerClass = player.Player.PlayerClass,
            PositionX = player.Player.PositionX, PositionY = player.Player.PositionY
        };

        // the process is gone: another world reads the row
        using var restarted = new TickWorld(0, 0);
        var (back, _) = NewPlayer(row, restarted);
        back.PositionX = row.PositionX;
        back.PositionY = row.PositionY;
        restarted.World.SpawnEntity(back);
        restarted.Tick();

        restarted.World.PlaceCount.Should().Be(0);
        (back.PositionX, back.PositionY).Should().Be((EXIT_X, EXIT_Y));
        back.SpawnedOn.Should().BeSameAs(restarted.World.GetMapByName("test_map"));
    }

    [Fact]
    public void ACopyThatCloses_TakesTheirPlacesAway_AndSendsThePlayersToTheExit_BeforeItIsEmptied()
    {
        var copy = Copy();
        var (player, connection) = NewPlayer();
        World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        World.SpawnEntity(player);
        _tick.Tick();

        copy.Closing = true;
        _tick.Tick();

        World.PlaceOf(player.Player.Id).Should().BeNull();
        copy.PlaceCount.Should().Be(0);
        (player.WarpTo is not null || connection.Closed).Should().BeTrue("on its way to the exit, or the session ends where it cannot go");
        player.SavePlayerSnapshot();
        (player.Player.PositionX, player.Player.PositionY).Should().Be((EXIT_X, EXIT_Y), "what is saved is the exit");
        World.Copies.Should().Contain(copy, "it leaves when its last entity has");

        Lose(player);
        _tick.Tick();
        World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void ItemsOnTheGroundOfACopy_AreLostWithIt_AndNothingIsLeft()
    {
        var copy = Copy();
        copy.AddGroundItem(new Pallasite.API.Core.Models.ItemInstance { ItemId = 1, Count = 1 }, ENTRY_X, ENTRY_Y, 1);
        _tick.Tick();
        copy.Entities.OfType<Pallasite.Game.World.Entities.GroundItem>().Should().ContainSingle("it lies on the copy");

        copy.Closing = true;
        _tick.Tick();
        _tick.Tick();

        copy.Entities.Should().BeEmpty("what lay on the ground goes with the copy");
        World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void ACharacterThatComesToACopyThatCloses_IsNotSpawned_AndNothingIsLeftHalfIn()
    {
        var copy = Copy();
        var (player, _) = NewPlayer();
        World.Enter(player.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        copy.Closing = true;

        World.SpawnEntity(player);

        player.LeftTheGame.Should().BeTrue();
        World.GetPlayerByPid(player.Player.Id).Should().BeNull("it is not among the players of the world");
        copy.PlayerCount.Should().Be(0);
    }

    [Fact]
    public void ARefusedSpawnOnAClosingCopy_LeavesNothingRegistered_AndTheNextLoginComesIn()
    {
        var copy = Copy();
        var (first, _) = NewPlayer();
        World.Enter(first.Player.Id, copy, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        copy.Closing = true;

        World.SpawnEntity(first);

        World.GetPlayer(first.Name).Should().BeNull("the name is not taken by a player that never came in");
        World.GetPlayerByPid(first.Player.Id).Should().BeNull();
        _tick.Tick(); // the copy ends its places
        var (again, _) = NewPlayer(first.Player);
        World.SpawnEntity(again);
        _tick.Tick();
        World.GetPlayer(first.Name).Should().BeSameAs(again, "the next login is not refused as a second entry");
        again.SpawnedOn.Should().BeSameAs(World.GetMapByName("test_map"));
    }

    [Fact]
    public void WhatFallsInAClosingCopy_IsNotKept()
    {
        var copy = Copy();
        copy.Closing = true;
        copy.AddGroundItem(new ItemInstance { ItemId = 1, Count = 1 }, ENTRY_X, ENTRY_Y, 10);
        _tick.Tick();
        copy.Entities.Should().BeEmpty();
    }

    [Fact]
    public void CopiesThatWaitForTheirFirstPlayer_AreLimitedPerOwner()
    {
        var first = Copy(owner: 7);
        first.Should().NotBeNull();
        World.MakeCopy("test_map", 7).Should().BeNull("the first one waits still");
        World.MakeCopy("test_map", 8).Should().NotBeNull("another owner");
        World.MakeCopy("test_map").Should().NotBeNull("no owner: no limit");
        World.MakeCopy("test_map").Should().NotBeNull();

        var (player, _) = NewPlayer();
        World.Enter(player.Player.Id, first, (ENTRY_X, ENTRY_Y), (EXIT_X, EXIT_Y));
        World.SpawnEntity(player);
        _tick.Tick();

        World.MakeCopy("test_map", 7).Should().NotBeNull("the first one has its player");
    }

    [Fact]
    public void TheOwnerIsAPartyId_ALong_AboveWhatAnUintHolds()
    {
        const long party = 7_000_000_000;
        Copy(owner: party).Owner.Should().Be(party);
        World.MakeCopy("test_map", party).Should().BeNull("the first one waits still");
        World.MakeCopy("test_map", party + (1L << 32)).Should().NotBeNull("it is another party, not the same one cut to 32 bits");
    }

    [Fact]
    public void ACopyThatIsClosingDoesNotCountAsWaiting()
    {
        var first = Copy(owner: 9);
        first.Closing = true;
        World.MakeCopy("test_map", 9).Should().NotBeNull();
    }

    [Theory]
    [InlineData(30, 300, 180, 1, true)]
    [InlineData(0, 10, 10, 1, true)]
    [InlineData(500, 86_400, 86_400, 10, true)]
    [InlineData(501, 300, 180, 1, false)]
    [InlineData(30, 9, 180, 1, false)]
    [InlineData(30, 0, 180, 1, false)]
    [InlineData(30, 300, 9, 1, false)]
    [InlineData(30, 300, 180, 0, false)]
    [InlineData(-1, 300, 180, 1, false)]
    public void TheOptionsOfTheCopies_HaveALowerAndAnUpperBound(int max, int idle, int absent, int waiting, bool valid) =>
        new DungeonOptions { MaxCopies = max, IdleSeconds = idle, AbsentSeconds = absent, MaxWaitingPerOwner = waiting }.IsValid.Should().Be(valid);
}
